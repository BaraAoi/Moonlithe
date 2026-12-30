using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Moonlithe;

// Runs the unmodified TgWsProxy next to its own TgWsProxy_data folder (its portable mode),
// so a separately installed copy keeps its settings. No administrator rights.
internal sealed class TelegramProxy(string folder) : IDisposable
{
    internal const string Busy="Уже запущен отдельный TG WS Proxy. Закрой его через значок в трее, чтобы управлять отсюда.";
    ManagedChild? child;
    internal static string Program(string folder)=>Path.Combine(folder,"TgWsProxy.exe");
    string Data=>Path.Combine(folder,"TgWsProxy_data");
    string Config=>Path.Combine(Data,"config.json");
    internal bool Running=>child is {Exited:false};
    // The program allows one copy per Windows session and holds this mutex.
    internal bool External
    {
        get
        {
            if(Running || !Mutex.TryOpenExisting(@"Local\TgWsProxy_SingleInstance",out var other))return false;
            other.Dispose();return true;
        }
    }

    internal sealed record Address(string Host,int Port,string Secret)
    {
        // The same form as in the tray menu of the program.
        internal string Link=>$"tg://proxy?server={Host}&port={Port}&secret=dd{Secret}";
    }

    // The settings window of the program may change any of these, so they are read every time.
    internal Address? Read()
    {
        try
        {
            if(!File.Exists(Config) || new FileInfo(Config).Length>1_000_000)return null;
            var root=JsonNode.Parse(File.ReadAllText(Config))!;
            string host=(string?)root["host"]??"127.0.0.1",secret=(string?)root["secret"]??"";
            int port=(int?)root["port"]??1443;
            if(host=="0.0.0.0")host="127.0.0.1";
            return IPAddress.TryParse(host,out _) && port is >0 and <65536 && Regex.IsMatch(secret,@"\A[0-9a-fA-F]{32}\z")
                ?new(host,port,secret):null;
        }
        catch(Exception e) when(e is IOException or JsonException or InvalidOperationException or FormatException or UnauthorizedAccessException){return null;}
    }

    static bool Free(int port)
    {
        try{using var s=new TcpListener(IPAddress.Loopback,port);s.Start();return true;}
        catch(SocketException){return false;}
    }

    internal Address Prepare()
    {
        if(File.Exists(Config))
            return Read()??throw new InvalidDataException("Не удалось прочитать настройки TG WS Proxy: "+Config);
        Directory.CreateDirectory(Data);
        // Telegram remembers the port, so it is chosen once.
        var made=new Address("127.0.0.1",Free(1443)?1443:Engines.FreePort(),Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());
        // Moonlithe updates the file, and shows the link and the IPv6 hint in its own window.
        File.WriteAllText(Config,JsonSerializer.Serialize(new{host=made.Host,port=made.Port,secret=made.Secret,
            check_updates=false,language="ru",appearance="dark"},new JsonSerializerOptions{WriteIndented=true}),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Data,".first_run_done_mtproto"),"");
        File.WriteAllText(Path.Combine(Data,".ipv6_warned"),"");
        return made;
    }

    internal async Task<Address> Start(string sha,CancellationToken cancel)
    {
        if(Running)return Read()??Prepare();
        if(External)throw new InvalidOperationException(Busy);
        Stopped();
        var address=Prepare();
        if(!Free(address.Port))throw new InvalidOperationException($"Порт {address.Port} занят другой программой. Закрой её и попробуй снова.");
        using(var file=File.Open(Program(folder),FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if(Convert.ToHexString(await SHA256.HashDataAsync(file,cancel))!=sha)
                throw new InvalidDataException("Файл TG WS Proxy изменился. Скачай его заново.");
            child=new ManagedChild(Process.Start(new ProcessStartInfo(Program(folder)){WorkingDirectory=folder,UseShellExecute=false})
                ??throw new InvalidOperationException("TG WS Proxy не запустился."));
        }
        try
        {
            var timer=Stopwatch.StartNew();
            while(timer.Elapsed<TimeSpan.FromSeconds(30))
            {
                cancel.ThrowIfCancellationRequested();
                if(!Running)throw new InvalidOperationException("TG WS Proxy закрылся сразу после запуска. Подробности в "+Path.Combine(Data,"proxy.log"));
                try
                {
                    using var probe=new TcpClient();
                    await probe.ConnectAsync(IPAddress.Loopback,address.Port,cancel).AsTask().WaitAsync(TimeSpan.FromSeconds(1),cancel);
                    return address;
                }
                catch(SocketException){}catch(TimeoutException){}
                await Task.Delay(250,cancel);
            }
            throw new InvalidOperationException($"TG WS Proxy не открыл порт {address.Port}.");
        }
        catch{await Stop();throw;}
    }

    delegate bool WindowVisitor(IntPtr window,IntPtr state);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowVisitor visit,IntPtr state);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassNameW(IntPtr window,StringBuilder name,int length);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr window,uint message,IntPtr w,IntPtr l);

    // What «Выход» in the tray menu of the program does: its icon library (pystray) waits for
    // this message on its window. The program then removes the icon and its temporary files.
    void AskToExit(ManagedChild target)
    {
        const uint stop=0x400+10;
        EnumWindows((window,_)=>{
            var name=new StringBuilder(256);
            GetClassNameW(window,name,name.Capacity);
            if(name.ToString().EndsWith("SystemTrayIcon",StringComparison.Ordinal))
            {
                GetWindowThreadProcessId(window,out uint pid);
                if(target.Owns((int)pid))PostMessageW(window,stop,0,0);
            }
            return true;
        },0);
    }

    internal async Task Stop()
    {
        if(child is not {} target)return;
        // The port opens before the tray icon, so right after a start there may be nobody to ask yet.
        var exit=target.Exited?Task.CompletedTask:target.Process.WaitForExitAsync();
        for(int i=0;i<16 && !exit.IsCompleted;i++)
        {
            AskToExit(target);
            await Task.WhenAny(exit,Task.Delay(500));
        }
        Stopped();
    }
    void Stopped(){child?.Dispose();child=null;}
    public void Dispose()=>Stopped();
}
