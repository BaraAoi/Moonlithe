using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace Moonlithe;

// One connection of this computer. Way is the last step out of the tunnel: direct, dpi, gentle, vpn or v and the key of a server.
internal sealed record Connection(string Id,string Host,string Address,int Port,string App,bool Udp,long Up,long Down,DateTimeOffset Started,string Way)
{
    internal const int Limit=400;

    // An answer of the core.
    internal static Connection Read(JsonElement item)
    {
        var about=item.GetProperty("metadata");
        string Text(string name)=>about.TryGetProperty(name,out var v) && v.ValueKind==JsonValueKind.String?v.GetString()!:"";
        long Count(string name)=>item.TryGetProperty(name,out var v) && v.TryGetInt64(out long n)?n:0;
        string path=Text("processPath");
        // The core may add the name of the Windows user in brackets.
        int user=path.IndexOf(".exe (",StringComparison.OrdinalIgnoreCase);
        if(user>=0)path=path[..(user+4)];
        var chain=item.GetProperty("chains").EnumerateArray().Select(x=>x.GetString()??"").ToArray();
        string host=Text("host").TrimEnd('.').ToLowerInvariant(),address=Text("destinationIP");
        return new(item.GetProperty("id").GetString()??"",host==address?"":host,address,int.TryParse(Text("destinationPort"),out int port)?port:0,
            Path.GetFileName(path),Text("network")=="udp",Count("upload"),Count("download"),
            item.TryGetProperty("start",out var at) && at.TryGetDateTimeOffset(out var time)?time:default,chain.FirstOrDefault()??"direct");
    }

    // How it goes now. zapret works on packets of direct connections, so the rule tells about it.
    internal Route Mode(Profile rules)
    {
        if(Way is "dpi" or "gentle")return Route.Dpi;
        if(Way!="direct")return Route.Vpn;
        return Match(rules).Mode==Route.Dpi?Route.Dpi:Route.Direct;
    }
    internal (Route Mode,string Match,Rule? Rule) Match(Profile rules)
    {
        try{return rules.Decide(Host!=""?Host:Address,App);}
        catch(InvalidDataException){return (rules.Default,"",null);}
    }

    // example.co.uk of a.b.example.co.uk. Good enough for a rule: it covers the subdomains.
    static readonly HashSet<string> Second=["co","com","org","net","gov","edu","ac","ne","or","msk","spb"];
    internal static string Site(string host)
    {
        var parts=host.Split('.');
        if(parts.Length<3 || IPAddress.TryParse(host,out _))return host;
        return string.Join('.',parts[^(parts[^1].Length==2 && Second.Contains(parts[^2])?3:2)..]);
    }
}

// What one program does with one site. Only that much is worth a line in the list.
internal sealed record Talk(string Site,string App,Connection[] Items)
{
    internal string Key=>Site+"|"+App;
    // The name is missing when Windows does not tell it. Then the program is all there is to choose by.
    internal bool Named=>Items[0].Host!="";
    internal string Title=>Site!=""?Site:App;
    internal long Bytes=>Items.Sum(c=>c.Up+c.Down);
    internal static Talk[] Group(IEnumerable<Connection> all)=>all
        .GroupBy(c=>(Site:c.Host!=""?Connection.Site(c.Host):c.App!=""?"":c.Address,c.App.ToLowerInvariant()))
        .Select(g=>new Talk(g.Key.Site,g.First().App,[..g])).ToArray();

    // A rule for it. A service from the catalog comes with all its addresses, otherwise half of it would stay behind.
    internal Rule Suggest(IReadOnlyCollection<Rule> rules,Route mode)
    {
        var taken=rules.SelectMany(r=>r.Targets()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string host=Named?Items[0].Host:"";
        var service=host==""?Catalog.Services.FirstOrDefault(s=>App!="" && s.Programs.Split(',').Contains(App,StringComparer.OrdinalIgnoreCase)):
            Catalog.Services.FirstOrDefault(s=>s.Sites.Split(',').Any(d=>host==d || host.EndsWith("."+d,StringComparison.OrdinalIgnoreCase)));
        string name=service?.Name??(Site!=""?Site:Path.GetFileNameWithoutExtension(App));
        string own=Site!=""?Site:App;
        var targets=(service?.All.Split(',')??[own]).Where(t=>!taken.Contains(t)).ToArray();
        if(targets.Length==0)targets=[own];
        name=name[..Math.Min(48,name.Length)];
        for(int i=2;rules.Any(r=>r.Name.Equals(name,StringComparison.OrdinalIgnoreCase));i++)
            name=(own.Length>44?own[..44]:own)+(i==2?"":" "+(i-1));
        return Rule.Create(name,string.Join(',',targets),mode);
    }

    internal static string Size(long bytes)=>bytes<1024?"":bytes<1048576?$"{bytes/1024} КБ":bytes<1073741824?$"{bytes/1048576.0:0.#} МБ":$"{bytes/1073741824.0:0.##} ГБ";
}

// Without a tunnel there is no core to ask. Windows itself knows which program is connected where,
// and its DNS cache tells the names. No administrator rights, nothing is captured.
internal sealed class SystemConnections
{
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table,ref int size,bool sort,int family,int kind,uint reserved);
    [DllImport("dnsapi.dll")] static extern bool DnsGetCacheDataTable(out IntPtr first);
    [DllImport("dnsapi.dll",CharSet=CharSet.Unicode)] static extern int DnsQuery_W(string name,ushort type,uint options,IntPtr extra,out IntPtr records,IntPtr reserved);
    [DllImport("dnsapi.dll")] static extern void DnsFree(IntPtr data,int kind);
    const int Established=5,ByProcess=4,FromCache=0x10;
    Dictionary<string,string> names=[];
    DateTimeOffset read;

    static byte[] Table(int family)
    {
        int size=0;
        GetExtendedTcpTable(IntPtr.Zero,ref size,false,family,ByProcess,0);
        for(int attempt=0;attempt<4;attempt++)
        {
            size+=4096;
            var place=Marshal.AllocHGlobal(size);
            try
            {
                if(GetExtendedTcpTable(place,ref size,false,family,ByProcess,0)!=0)continue;
                var data=new byte[size];Marshal.Copy(place,data,0,size);return data;
            }
            finally{Marshal.FreeHGlobal(place);}
        }
        return new byte[4];
    }
    internal static List<(IPAddress Remote,int Port,int Local,int Pid)> Tcp()
    {
        var found=new List<(IPAddress,int,int,int)>();
        foreach(var (family,row,remote,state,local) in new[]{(2,24,12,0,8),(23,56,24,48,20)})
        {
            var data=Table(family);
            int count=BitConverter.ToInt32(data,0);
            for(int i=0,at=4;i<count && at+row<=data.Length;i++,at+=row)
            {
                if(BitConverter.ToInt32(data,at+state)!=Established)continue;
                int width=family==2?4:16,port=at+remote+(family==2?4:20);
                var address=new IPAddress(data.AsSpan(at+remote,width));
                if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
                found.Add((address,data[port]<<8|data[port+1],data[at+local]<<8|data[at+local+1],BitConverter.ToInt32(data,at+row-4)));
            }
        }
        return found;
    }

    // Address to name for everything Windows has looked up and still remembers.
    internal static Dictionary<string,string> Names()
    {
        var found=new Dictionary<string,string>();
        try
        {
            if(!DnsGetCacheDataTable(out var entry))return found;
            while(entry!=IntPtr.Zero)
            {
                IntPtr next=Marshal.ReadIntPtr(entry),text=Marshal.ReadIntPtr(entry,8);
                ushort type=(ushort)Marshal.ReadInt16(entry,16);
                if(type is 1 or 28 && Marshal.PtrToStringUni(text) is {Length:>0} name && DnsQuery_W(name,type,FromCache,IntPtr.Zero,out var records,IntPtr.Zero)==0)
                {
                    for(var record=records;record!=IntPtr.Zero;record=Marshal.ReadIntPtr(record))
                    {
                        ushort kind=(ushort)Marshal.ReadInt16(record,16);
                        if(kind is not (1 or 28))continue;
                        var bytes=new byte[kind==1?4:16];Marshal.Copy(record+32,bytes,0,bytes.Length);
                        found[new IPAddress(bytes).ToString()]=name.TrimEnd('.').ToLowerInvariant();
                    }
                    DnsFree(records,1);
                }
                DnsFree(text,0);DnsFree(entry,0);
                entry=next;
            }
        }
        // Not documented by Microsoft. Without it the list shows addresses instead of names.
        catch(Exception e) when(e is EntryPointNotFoundException or DllNotFoundException){}
        return found;
    }

    static string Program(int pid)
    {
        try
        {
            using var process=Process.GetProcessById(pid);
            return process.ProcessName+".exe";
        }
        catch(Exception e) when(e is ArgumentException or InvalidOperationException or Win32Exception){return "";}
    }

    internal Connection[] Read()
    {
        var rows=Tcp().Where(r=>!Profile.IsLocal(r.Remote)).Take(Connection.Limit).ToArray();
        if(DateTimeOffset.UtcNow-read>TimeSpan.FromSeconds(4)){names=Names();read=DateTimeOffset.UtcNow;}
        var apps=rows.Select(r=>r.Pid).Distinct().ToDictionary(pid=>pid,Program);
        return rows.Select(r=>{
            string address=r.Remote.ToString();
            return new Connection($"{r.Local}-{address}-{r.Port}",names.GetValueOrDefault(address,""),address,r.Port,apps[r.Pid],false,0,0,default,"direct");
        }).ToArray();
    }
}
