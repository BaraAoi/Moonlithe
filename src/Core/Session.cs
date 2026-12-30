using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Moonlithe;

internal sealed record Request(Profile Plan,int Port);

// The UI stays at desktop privilege. Only the network worker needs UAC.
// The pipe carries typed rules, never commands, executable paths, or arbitrary sing-box JSON.
internal sealed class Session : IDisposable
{
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint id);
    NamedPipeServerStream? channel;
    StreamReader? reader;
    StreamWriter? writer;
    Process? worker;
    ManagedChild? proxy;
    int port;
    bool alternate;
    public bool Active {get;private set;}
    public string Label {get;private set;}="";
    internal string? CurrentStrategy {get;private set;}
    public int NativePid {get;private set;}
    public bool Healthy => Active && worker is {HasExited:false} && proxy is not {Exited:true};
    static StreamWriter Writer(Stream s)=>new(s,new UTF8Encoding(false),4096,true){AutoFlush=true};
    static StreamReader Reader(Stream s)=>new(s,Encoding.UTF8,false,4096,true);

    public static async Task<int> Serve(string token,int controller)
    {
        if(!Guid.TryParseExact(token,"N",out _))return 1;
        ManagedChild? engine=null, native=null;
        Profile? current=null;
        async Task Shutdown()
        {
            native?.Dispose();native=null;
            if(engine!=null){try{await engine.GracefulStop();}finally{engine.Dispose();engine=null;}}
        }
        using var pipe=new NamedPipeClientStream(".","moonlithe-"+token, PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(12000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var id) || id!=controller)return 2;
            using var parent=Process.GetProcessById(controller);
            if(!string.Equals(parent.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return 3;
            using var input=Reader(pipe);
            using var output=Writer(pipe);
            while(true)
            {
                var next=input.ReadLineAsync();
                var events=new List<Task>{next};
                if(engine!=null)events.Add(engine.Process.WaitForExitAsync());
                if(native!=null)events.Add(native.Process.WaitForExitAsync());
                if(await Task.WhenAny(events)!=next) return 4;
                var line=await next;
                if(line==null || line=="stop")break;
                if(line.Length>1500000)return 5;
                try
                {
                    // Reuse the authenticated worker and the existing tunnel during
                    // selection. Only the name of a built-in strategy may change.
                    if(line.StartsWith("strategy ",StringComparison.Ordinal))
                    {
                        if(current==null || native==null)throw new InvalidOperationException("Нет активного zapret.");
                        current.DpiStrategy=Strategies.Get(line[9..]).Name;
                        var candidate=EnginePlan.Create(current);
                        if(!candidate.Native || candidate.Tunnel!=(engine!=null))throw new InvalidOperationException("Проверь правила.");
                        if(Zapret.IsRunning(native.Process.Id))throw new InvalidOperationException(Zapret.Conflict);
                        native.Dispose();native=null;
                        native=await Zapret.Start(candidate);
                        await output.WriteLineAsync("ok "+native.Process.Id);
                        continue;
                    }
                    var r=JsonSerializer.Deserialize<Request>(line) ?? throw new InvalidDataException("Пустой профиль.");
                    var plan=EnginePlan.Create(r.Plan);
                    if(plan.Tunnel)TunnelGuard.EnsureAvailable();
                    var json=plan.Tunnel?Routing.Build(plan.Tun,r.Port):null;
                    if(json!=null)await Engines.Check(json);
                    if(plan.Native && Zapret.IsRunning(native?.Process.Id??0))throw new InvalidOperationException(Zapret.Conflict);
                    await Shutdown();
                    if(json!=null)engine=await Engines.StartCore(json);
                    if(plan.Native)native=await Zapret.Start(plan);
                    current=r.Plan;
                    await output.WriteLineAsync("ok "+(native?.Process.Id??0));
                }
                catch(Exception e)
                {
                    await output.WriteLineAsync("error "+Engines.Brief(e.Message).ReplaceLineEndings(" "));
                    break;
                }
            }
            return 0;
        }
        catch{return 6;}
        finally
        {
            await Shutdown();
        }
    }

    async Task ConnectWorker()
    {
        string token=Guid.NewGuid().ToString("N");
        channel=new NamedPipeServerStream("moonlithe-"+token,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        var si=new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=true,Verb="runas",
            WorkingDirectory=AppContext.BaseDirectory,Arguments=$"--network {token} {Environment.ProcessId}"};
        worker=Process.Start(si) ?? throw new InvalidOperationException("Не запущен сетевой процесс.");
        var connect=channel.WaitForConnectionAsync();
        if(await Task.WhenAny(connect,worker.WaitForExitAsync(),Task.Delay(16000))!=connect)
            throw new InvalidOperationException("Сетевой процесс не ответил. Нужен запуск от той же учётной записи Windows.");
        await connect;
        if(!GetNamedPipeClientProcessId(channel.SafePipeHandle,out var pid)||pid!=worker.Id)
            throw new InvalidOperationException("Ошибка проверки сетевого процесса.");
        writer=Writer(channel);
        reader=Reader(channel);
    }

    public async Task Apply(Profile p)
    {
        if (!p.Uses(Route.Vpn) && !p.Uses(Route.Dpi)) {await Stop();return;}
        p.Validated();
        if(!p.Uses(Route.Vpn)) {p.Vpn=null;p.Vless=null;}
        var plan=EnginePlan.Create(p);
        if(plan.Tunnel)TunnelGuard.EnsureAvailable();
        if(plan.Native && Zapret.IsRunning(NativePid))throw new InvalidOperationException(Zapret.Conflict);
        bool need=plan.Proxy;
        bool rotate=need && (proxy==null||proxy.Exited||alternate!=p.AlternateDpi);
        int nextPort=rotate?Engines.FreePort():port;
        ManagedChild? replacement=null;
        try
        {
            if(worker==null)await ConnectWorker();
            if(rotate) replacement=await Task.Run(()=>Engines.StartProxy(nextPort,p.AlternateDpi));
            await Exchange(JsonSerializer.Serialize(new Request(p,nextPort)),plan);
            if(!need||rotate){proxy?.Dispose();proxy=replacement;replacement=null;}
            port=nextPort;
            alternate=p.AlternateDpi;
            Active=true;
        }
        catch
        {
            replacement?.Dispose();
            await Stop();throw;
        }
    }

    async Task Exchange(string message,EnginePlan plan)
    {
        await writer!.WriteLineAsync(message).WaitAsync(TimeSpan.FromSeconds(8));
        var status=await reader!.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if(status==null || !status.StartsWith("ok ") || !int.TryParse(status[3..],out var pid) || plan.Native!=(pid>0))
            throw new InvalidOperationException(status?.Replace("error ","")??"Сетевой процесс завершился.");
        NativePid=pid;
        Label=plan.Label;
        CurrentStrategy=plan.StrategyName;
    }

    internal async Task SwitchStrategy(Profile source,string name)
    {
        if(!Healthy || NativePid==0)throw new InvalidOperationException("Сетевой процесс остановился.");
        source.DpiStrategy=Strategies.Get(name).Name;
        string suffix=CurrentStrategy!=null && Label.StartsWith(CurrentStrategy,StringComparison.Ordinal)
            ? Label[CurrentStrategy.Length..]:"";
        await Exchange("strategy "+source.DpiStrategy,EnginePlan.Create(source));
        Label=source.DpiStrategy+suffix;
    }

    public async Task Stop()
    {
        Active=false;
        try
        {
            if(writer!=null && channel?.IsConnected==true) await writer.WriteLineAsync("stop").WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch(Exception e) when (e is IOException or ObjectDisposedException or TimeoutException){}
        finally
        {
            channel?.Dispose();
            if(worker!=null) await Task.WhenAny(worker.WaitForExitAsync(),Task.Delay(4500));
            Dispose();
        }
    }
    public void Dispose()
    {
        Active=false;
        NativePid=0;Label="";CurrentStrategy=null;
        channel?.Dispose();channel=null; reader=null;writer=null;
        worker?.Dispose();worker=null;
        proxy?.Dispose();proxy=null;
    }
}
