using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Moonlithe;

// Zapret is the checksum of an installed release, null for the build in the package.
internal sealed record Request(Profile Plan,int Port,int GentlePort=0,string? Zapret=null,Relay? Relay=null);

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
    ManagedChild? proxy,gentle,xray;
    Relay? relay;
    string relayPlan="";
    int port,gentlePort;
    public bool Active {get;private set;}
    public string Label {get;private set;}="";
    internal string? CurrentStrategy {get;private set;}
    public int NativePid {get;private set;}
    // The rules in use. They may differ from the settings until the user applies those.
    internal Profile? Current {get;private set;}
    internal bool Tunnel {get;private set;}
    // One question and one answer at a time. After a late answer the line is out of step and is not used again.
    readonly SemaphoreSlim turn=new(1,1);
    bool broken;
    // A worker inside the tests. The real one is another process with administrator rights.
    internal (Stream From,Stream To)? Local {get;init;}
    internal bool Connected => Active && !broken && (Local!=null || worker is {HasExited:false});
    public bool Healthy => Connected && proxy is not {Exited:true} && gentle is not {Exited:true} && xray is not {Exited:true};
    static StreamWriter Writer(Stream s)=>new(s,new UTF8Encoding(false),4096,true){AutoFlush=true};
    static StreamReader Reader(Stream s)=>new(s,Encoding.UTF8,false,4096,true);

    public static async Task<int> Serve(string token,int controller)
    {
        if(!Guid.TryParseExact(token,"N",out _))return 1;
        using var worker=new Worker();
        using var pipe=new NamedPipeClientStream(".","moonlithe-"+token, PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(12000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var id) || id!=controller)return 2;
            using var parent=Process.GetProcessById(controller);
            if(!string.Equals(parent.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return 3;
            using var input=Reader(pipe);
            using var output=Writer(pipe);
            return await worker.Run(input,output);
        }
        catch{return 6;}
        finally{await worker.Finish();}
    }

    async Task ConnectWorker()
    {
        if(Local is {} pipes){reader=Reader(pipes.From);writer=Writer(pipes.To);return;}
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
        if(!p.Uses(Route.Vpn)) {p.Vpn=null;p.Node=null;}
        var plan=EnginePlan.Create(p);
        if(plan.Tunnel && Local==null)TunnelGuard.EnsureAvailable();
        // Later the worker looks for itself.
        if(plan.Native && !Active && Zapret.IsRunning())throw new InvalidOperationException(Zapret.Conflict);
        bool need=plan.Proxy && !p.AlternateDpi && (plan.Tun.Default==Route.Dpi || plan.Tun.Rules.Any(r=>r.Mode==Route.Dpi && !r.GentleDpi));
        bool needGentle=plan.Proxy && (p.AlternateDpi || plan.Tun.Rules.Any(r=>r.Mode==Route.Dpi && r.GentleDpi));
        if(port==0)port=Engines.FreePort();
        while(gentlePort==0 || gentlePort==port)gentlePort=Engines.FreePort();
        ManagedChild? first=null,second=null,third=null;
        // The new Xray starts next to the old one, which keeps working until the change is accepted.
        var nodes=plan.Tunnel?Relay.Needed([..p.Pins.Values,p.Node]):[];
        var point=relay??Relay.Create();
        string servers=nodes.Length==0?"":point.Configuration(nodes);
        bool sameRelay=servers==relayPlan && (nodes.Length==0 || xray is {Exited:false});
        if(!sameRelay){point=Relay.Create();servers=nodes.Length==0?"":point.Configuration(nodes);}
        bool sent=false;
        try
        {
            if(writer==null)await ConnectWorker();
            if(need && (proxy==null || proxy.Exited))first=await Task.Run(()=>Engines.StartProxy(port,false));
            if(needGentle && (gentle==null || gentle.Exited))second=await Task.Run(()=>Engines.StartProxy(gentlePort,true));
            if(!sameRelay)third=await Task.Run(()=>Relay.Start(point,nodes));
            var message=JsonSerializer.Serialize(new Request(p,port,gentlePort,Zapret.Package?.Sha,nodes.Length==0?null:point));
            if(message.Length>1500000)throw new InvalidDataException("Слишком большой профиль.");
            sent=true;
            await Exchange(message,plan);
            if(!need || first!=null){proxy?.Dispose();proxy=first;first=null;}
            if(!needGentle || second!=null){gentle?.Dispose();gentle=second;second=null;}
            if(!sameRelay){xray?.Dispose();xray=third;third=null;relay=point;relayPlan=servers;}
            Active=true;Current=p;Tunnel=plan.Tunnel;
        }
        catch(Exception e)
        {
            first?.Dispose();second?.Dispose();third?.Dispose();
            if(!Active || sent && e is not (Switchboard.Unchanged or Held))await Stop();
            throw;
        }
    }

    // The rules are closed by leak protection. The worker is alive and keeps trying.
    internal sealed class Held(string message):InvalidOperationException(message);

    async Task<string?> Ask(string message)
    {
        await turn.WaitAsync();
        try
        {
            if(broken || writer is not {} to || reader is not {} from)throw new InvalidOperationException("Сетевой процесс остановился.");
            broken=true;
            await to.WriteLineAsync(message).WaitAsync(TimeSpan.FromSeconds(8));
            var answer=await from.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
            broken=answer==null;
            return answer;
        }
        finally{turn.Release();}
    }
    async Task<T> Ask<T>(string message)
    {
        string name=message.Split(' ')[0]+" ";
        var answer=await Ask(message);
        if(answer?.StartsWith(name,StringComparison.Ordinal)!=true)throw new InvalidOperationException("Сетевой процесс остановился.");
        return JsonSerializer.Deserialize<T>(answer[name.Length..])!;
    }
    internal async Task<WorkerState> State()
    {
        var state=await Ask<WorkerState>("state");
        // zapret may have been started again.
        if(Active && state.Native!=0)NativePid=state.Native;
        return state;
    }
    // Through the running core, so exactly the way the traffic goes. Null: no answer in five seconds.
    internal Task<int?[]> Delays(IEnumerable<string> tags)=>Ask<int?[]>("delay "+string.Join(' ',tags));
    internal Task<Connection[]> Connections()=>Ask<Connection[]>("connections");

    async Task Exchange(string message,EnginePlan plan)
    {
        var status=await Ask(message);
        if(status?.StartsWith("held ",StringComparison.Ordinal)==true)throw new Held(status[5..]);
        if(status?.StartsWith("unchanged ",StringComparison.Ordinal)==true)throw new Switchboard.Unchanged(status[10..]);
        if(status?.StartsWith("restored ",StringComparison.Ordinal)==true && int.TryParse(status[9..],out int restored))
        {
            NativePid=restored;
            throw new Switchboard.Unchanged("Изменения не прошли проверку. Восстановлено предыдущее подключение.");
        }
        // Next to a working VPN zapret may still be waiting for its next start.
        if(status==null || !status.StartsWith("ok ") || !int.TryParse(status[3..],out var pid) || (pid>0?!plan.Native:plan.Native && !(Active && plan.Tunnel)))
            throw new InvalidOperationException(status?.Replace("error ","")??"Сетевой процесс завершился.");
        NativePid=pid;
        Label=plan.Label;
        CurrentStrategy=plan.StrategyName;
    }

    internal async Task SwitchStrategy(Profile source,string name)
    {
        if(!Healthy)throw new InvalidOperationException("Сетевой процесс остановился.");
        if(NativePid==0)throw new InvalidOperationException("zapret сейчас не работает.");
        source.DpiStrategy=Strategies.Get(name).Name;
        string suffix=CurrentStrategy!=null && Label.StartsWith(CurrentStrategy,StringComparison.Ordinal)
            ? Label[CurrentStrategy.Length..]:"";
        await Exchange("strategy "+source.DpiStrategy,EnginePlan.Create(source));
        Label=source.DpiStrategy+suffix;
        if(Current!=null)Current.DpiStrategy=source.DpiStrategy;
    }

    public async Task Stop()
    {
        Active=false;
        try
        {
            if(writer!=null && (Local!=null || channel?.IsConnected==true)) await writer.WriteLineAsync("stop").WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch(Exception e) when (e is IOException or InvalidOperationException or TimeoutException){}
        finally
        {
            channel?.Dispose();
            if(worker!=null) await Task.WhenAny(worker.WaitForExitAsync(),Task.Delay(4500));
            Dispose();
        }
    }
    public void Dispose()
    {
        Active=broken=false;
        NativePid=0;Label="";CurrentStrategy=null;Current=null;
        channel?.Dispose();channel=null; reader=null;writer=null;
        worker?.Dispose();worker=null;
        proxy?.Dispose();proxy=null;
        gentle?.Dispose();gentle=null;
        xray?.Dispose();xray=null;relay=null;relayPlan="";
        port=gentlePort=0;
    }
}
