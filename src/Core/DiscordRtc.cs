using System.Globalization;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Read only recent RTC transitions from the stable desktop client's diagnostic
// log. Never copy log lines, channel IDs, URLs with queries or account data.
internal sealed record DiscordRtc(DateTime At,string State,Uri? Endpoint,DateTime EndpointAt)
{
    internal static readonly DiscordRtc Unknown=new(default,"",null,default);
    internal bool Connected=>State=="RTC_CONNECTED";
    internal bool Failed=>State is "WS_FAILED" or "UDP_FAILED";
    internal string Status=>State switch {
        "RTC_CONNECTED"=>"Discord подтвердил подключение к голосу",
        "WS_FAILED"=>"Discord не открыл голосовой WebSocket",
        "UDP_FAILED"=>"Соединение прервалось на этапе RTC",
        "CONNECTING"=>"Discord открывает голосовой WebSocket",
        "RTC_CONNECTING"=>"Discord устанавливает соединение RTC",
        "AUTHENTICATING"=>"Discord проходит авторизацию на голосовом узле",
        "DISCONNECTED"=>"Discord вышел из голосового канала",
        _=>"Нет свежих данных о голосе. Зайди в канал в приложении Discord."
    };
    internal string Description=>At==default?Status:$"{At:HH:mm:ss}   ·   {Status}";
    const string Connect="[RTCControlSocket(default)] [CONNECT] ";
    const string Control="[RTCControlSocket(default)] [WS CLOSED]";
    const string Change=", default)] RTC connection state: ";
    static readonly Regex Address=new(@"^wss://([a-z0-9][a-z0-9-]{0,62}\.discord\.media):(443|2053|2083|2087|2096|8443)/(?:\?[^\s]*)?$",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    internal static bool Allowed(Uri uri)=>uri.IsAbsoluteUri && uri.Scheme=="wss" && uri.UserInfo==""
        && uri.HostNameType==UriHostNameType.Dns && uri.Fragment=="" && uri.PathAndQuery=="/?v=8"
        && Address.IsMatch("wss://"+uri.Host+":"+uri.Port+"/");

    internal static DiscordRtc Read()
    {
        try
        {
            string file=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"discord","logs","renderer_js.log");
            using var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            var length=stream.Length;
            var bytes=new byte[(int)Math.Min(length,512*1024)];
            stream.Position=length-bytes.Length;
            int n=stream.ReadAtLeast(bytes,bytes.Length,false);
            using var reader=new StringReader(Encoding.UTF8.GetString(bytes,0,n));
            return Parse(reader,DateTime.Now);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {return Unknown;}
    }

    internal static DiscordRtc Parse(TextReader input,DateTime now)
    {
        DateTime changed=default,seen=default;
        string state="";
        Uri? server=null;
        while(input.ReadLine() is string line)
        {
            if(line.Length is <40 or >4096 || line[0]!='[' || !line.Contains("[RTC",StringComparison.Ordinal)
                || !DateTime.TryParseExact(line.AsSpan(1,23),"yyyy-MM-dd HH:mm:ss.fff",CultureInfo.InvariantCulture,
                    DateTimeStyles.None,out var when) || when>now.AddSeconds(3) || when<now.AddHours(-2))continue;
            int connect=line.IndexOf(Connect,StringComparison.Ordinal);
            if(connect>=0)
            {
                var match=Address.Match(line[(connect+Connect.Length)..].Trim());
                server=match.Success?new Uri("wss://"+match.Groups[1].Value+":"+match.Groups[2].Value+"/?v=8"):null;
                seen=when;
                state="CONNECTING";changed=when;
                continue;
            }
            if(line.Contains(Control,StringComparison.Ordinal) && line.Contains("clean: false",StringComparison.Ordinal))
            {state="WS_FAILED";changed=when;continue;}
            if(!line.Contains("[RTCConnection(",StringComparison.Ordinal))continue;
            int change=line.IndexOf(Change,StringComparison.Ordinal);
            if(change<0)continue;
            string transition=line[(change+Change.Length)..].Trim();
            var parts=transition.Split(" => ");
            if(parts.Length!=2)continue;
            if(parts[1]=="DISCONNECTED" && (state=="WS_FAILED" || parts[0]=="DISCONNECTED"))continue;
            state=parts[1] switch {
                "CONNECTING" or "RTC_CONNECTING" or "AUTHENTICATING" or "RTC_CONNECTED"=>parts[1],
                "DISCONNECTED" when parts[0]=="RTC_CONNECTING"=>"UDP_FAILED",
                "DISCONNECTED"=>"DISCONNECTED",
                _=>""
            };
            changed=when;
        }
        if(changed<now.AddMinutes(-10)){state="";changed=default;}
        return new(changed,state,server,seen);
    }
}
