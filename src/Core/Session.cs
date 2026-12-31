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
    public bool Healthy => Active && worker is {HasExited:false} && proxy is not {Exited:true} && gentle is not {Exited:true} && xray is not {Exited:true};
    static StreamWriter Writer(Stream s)=>new(s,new UTF8Encoding(false),4096,true){AutoFlush=true};
    static StreamReader Reader(Stream s)=>new(s,Encoding.UTF8,false,4096,true);

    public static async Task<int> Serve(string token,int controller)
    {
        if(!Guid.TryParseExact(token,"N",out _))return 1;
        ManagedChild? engine=null, native=null;
        Profile? current=null;
        var board=new Switchboard();
        string? activeJson=null;
        EnginePlan? previous=null;
        bool chosen=false;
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
                bool untouched=true;
                bool rebuild=false;
                string? changedJson=null;
                string? oldStrategy=current?.DpiStrategy;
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
                        if(previous==null || !candidate.NativeArgs.SequenceEqual(previous.NativeArgs))
                        {
                            untouched=false;
                            native.Dispose();native=null;
                            native=await Zapret.Start(candidate);
                        }
                        previous=candidate;
                        await output.WriteLineAsync("ok "+native.Process.Id);
                        continue;
                    }
                    var r=JsonSerializer.Deserialize<Request>(line) ?? throw new InvalidDataException("Пустой профиль.");
                    // One zapret build for the whole life of the worker. The checksum only
                    // names a folder; its files are verified here again.
                    if(!chosen){Zapret.Use(r.Zapret==null?null:ZapretPackage.Open(EngineStore.Folder,r.Zapret));chosen=true;}
                    else if(r.Zapret!=Zapret.Package?.Sha)throw new InvalidOperationException("Версия zapret изменилась. Выключи и снова включи правила.");
                    var plan=EnginePlan.Create(r.Plan);
                    if(plan.Tunnel)TunnelGuard.EnsureAvailable();
                    var json=plan.Tunnel?Routing.Build(plan.Tun,r.Port,board:board,gentlePort:r.GentlePort,relay:r.Relay):null;
                    if(json!=null)await Engines.Check(json);
                    if(plan.Native && Zapret.IsRunning(native?.Process.Id??0))throw new InvalidOperationException(Zapret.Conflict);
                    bool keep=engine!=null && json!=null && activeJson!=null && Switchboard.Compatible(activeJson,json);
                    bool sameFilter=previous!=null && previous.NativeArgs.SequenceEqual(plan.NativeArgs)
                        && previous.Tunnel==plan.Tunnel && (!plan.Tunnel || keep);
                    untouched=false;
                    if(keep)
                    {
                        rebuild=true;
                        await board.Apply(activeJson!,json!);
                        rebuild=false;
                        changedJson=json;
                    }
                    else if(engine!=null || json!=null)
                    {
                        rebuild=true;
                        await Shutdown();
                        if(json!=null)engine=await Engines.StartCore(json);
                    }
                    if(!sameFilter){native?.Dispose();native=null;}
                    if(plan.Native && native==null)native=await Zapret.Start(plan);
                    activeJson=json;previous=plan;
                    current=r.Plan;
                    await output.WriteLineAsync("ok "+(native?.Process.Id??0));
                }
                catch(Exception e)
                {
                    if(previous!=null && current!=null)
                    {
                        if(oldStrategy!=null)current.DpiStrategy=oldStrategy;
                        if(untouched || e is Switchboard.Unchanged)
                        {
                            await output.WriteLineAsync("unchanged "+Engines.Brief(e.Message).ReplaceLineEndings(" "));
                            continue;
                        }
                        // Failed reload of a native module must not take down
                        // an independent VPN. Restore the last accepted plan.
                        try
                        {
                            if(changedJson!=null && activeJson!=null)
                            {
                                try{await board.Apply(changedJson,activeJson);}
                                catch{rebuild=true;}
                            }
                            if(rebuild)await Shutdown();
                            if(previous.Tunnel && engine==null && activeJson!=null)engine=await Engines.StartCore(activeJson);
                            if(previous.Native && native==null)native=await Zapret.Start(previous);
                            if(previous.Tunnel==(engine!=null) && previous.Native==(native!=null))
                            {
                                await output.WriteLineAsync("restored "+(native?.Process.Id??0));
                                continue;
                            }
                        }
                        catch{}
                    }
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
        if(!p.Uses(Route.Vpn)) {p.Vpn=null;p.Node=null;}
        var plan=EnginePlan.Create(p);
        if(plan.Tunnel)TunnelGuard.EnsureAvailable();
        if(plan.Native && Zapret.IsRunning(NativePid))throw new InvalidOperationException(Zapret.Conflict);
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
            if(worker==null)await ConnectWorker();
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
            Active=true;
        }
        catch(Exception e)
        {
            first?.Dispose();second?.Dispose();third?.Dispose();
            if(!Active || sent && e is not Switchboard.Unchanged)await Stop();
            throw;
        }
    }

    async Task Exchange(string message,EnginePlan plan)
    {
        await writer!.WriteLineAsync(message).WaitAsync(TimeSpan.FromSeconds(8));
        var status=await reader!.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if(status?.StartsWith("unchanged ",StringComparison.Ordinal)==true)throw new Switchboard.Unchanged(status[10..]);
        if(status?.StartsWith("restored ",StringComparison.Ordinal)==true && int.TryParse(status[9..],out int restored))
        {
            NativePid=restored;
            throw new Switchboard.Unchanged("Изменения не прошли проверку. Восстановлено предыдущее подключение.");
        }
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
        gentle?.Dispose();gentle=null;
        xray?.Dispose();xray=null;relay=null;relayPlan="";
        port=gentlePort=0;
    }
}
