using System.Text.RegularExpressions;

namespace Moonlithe;

// What the window asks about between changes of the rules.
internal sealed record WorkerState(bool Blocked,int Restarts,int Native,string? Problem);

// The privileged side: one tunnel and one zapret, driven by lines from the window.
// If the core stops by itself it is started again. With leak protection nothing goes out in the meantime.
internal sealed class Worker : IDisposable
{
    readonly Switchboard board=new();
    ManagedChild? engine,native;
    Profile? current;
    EnginePlan? previous;
    string? activeJson,problem;
    bool chosen,lost;
    // Said until the protection works again. A core that starts does not make it work.
    string? open;
    int restarts;
    readonly Pace core=new(),filter=new();

    // A module that stops soon after its start is started again later and later.
    sealed class Pace
    {
        DateTimeOffset started,next;
        internal int Failures {get;private set;}
        internal bool Due=>DateTimeOffset.UtcNow>=next;
        internal Task Wait=>Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp((next-DateTimeOffset.UtcNow).TotalMilliseconds,20,60000)));
        internal void Started()=>started=DateTimeOffset.UtcNow;
        internal void Failed(TimeSpan pause){Failures++;next=DateTimeOffset.UtcNow+pause*Math.Min(Failures,6);}
        internal void Stopped(TimeSpan pause)
        {
            if(DateTimeOffset.UtcNow-started<pause){Failed(pause);return;}
            Failures=0;next=default;
        }
        internal void Reset(){Failures=0;next=default;}
    }
    // Replaced in the tests, which have neither administrator rights nor a TUN.
    internal ILeakBlock Block {get;init;}=new LeakBlock();
    internal Func<Request,EnginePlan,Switchboard,string> Configure {get;init;}=(r,plan,board)=>{
        TunnelGuard.EnsureAvailable();
        return Routing.Build(plan.Tun,r.Port,board:board,gentlePort:r.GentlePort,relay:r.Relay);
    };
    internal Func<EnginePlan,Task<ManagedChild>> Filter {get;init;}=Zapret.Start;
    internal Func<int,bool> Taken {get;init;}=Zapret.IsRunning;
    internal TimeSpan Pause {get;init;}=TimeSpan.FromSeconds(5);
    internal int EnginePid=>engine is {Exited:false}?engine.Process.Id:0;

    static bool Guarded(Profile? p,EnginePlan? plan)=>p is {LeakGuard:true} && plan?.Tun.Uses(Route.Vpn)==true;

    async Task Shutdown()
    {
        native?.Dispose();native=null;
        await StopCore();
    }
    async Task StopCore()
    {
        if(engine!=null){try{await engine.GracefulStop();}finally{engine.Dispose();engine=null;}}
    }
    async Task StartCore(string json)
    {
        engine=await Engines.StartCore(json);
        core.Started();lost=false;problem=null;
        Block.Release();
    }
    async Task StartFilter(EnginePlan plan){native=await Filter(plan);filter.Started();}
    // A working VPN does not go down together with zapret.
    void FilterFailed(string reason)
    {
        native?.Dispose();native=null;
        filter.Failed(Pause);problem="zapret не запускается. "+reason;
    }
    bool FilterWanted=>native==null && !lost && previous is {Native:true,Tunnel:true} && filter.Failures<3;

    // False when there is nothing left to hold and the worker should end.
    async Task<bool> Recover()
    {
        if(previous==null || current==null)return false;
        bool guard=Guarded(current,previous);
        if(native is {Exited:true})
        {
            native.Dispose();native=null;
            if(!previous.Tunnel)return false;
            filter.Stopped(Pause);
            if(filter.Failures>=3)problem="zapret останавливается сразу после запуска. Выбери другую стратегию.";
        }
        if(previous.Tunnel && engine is not {Exited:false})
        {
            if(guard)Protect();
            engine?.Dispose();engine=null;
            if(!lost){lost=true;core.Stopped(Pause);}
            if(!guard && core.Failures>=3)return false;
            if(!core.Due)return true;
            try{await StartCore(activeJson!);restarts++;}
            catch(Exception e)
            {
                core.Failed(Pause);
                problem="Движок VPN не запускается. "+Engines.Brief(e.Message);
                return guard || core.Failures<3;
            }
            // zapret looks past the adapter of the old core, and the new one has another.
            native?.Dispose();native=null;filter.Reset();
        }
        if(FilterWanted && filter.Due)
        {
            try{await StartFilter(previous);restarts++;problem=null;}
            catch(Exception e){FilterFailed(Engines.Brief(e.Message));}
        }
        return true;
    }
    // Without administrator rights or with a broken firewall service the rules still work, only without the block.
    void Protect()
    {
        try{Block.Engage();open=null;}
        catch(Exception e) when(e is System.ComponentModel.Win32Exception or DllNotFoundException)
        {open="Защита от утечки не работает. "+Engines.Brief(e.Message);}
    }

    internal async Task<int> Run(StreamReader input,StreamWriter output)
    {
        var next=input.ReadLineAsync();
        while(true)
        {
            var events=new List<Task>{next};
            if(engine!=null)events.Add(engine.Exit);
            else if(lost)events.Add(core.Wait);
            if(native!=null)events.Add(native.Exit);
            else if(FilterWanted)events.Add(filter.Wait);
            if(await Task.WhenAny(events)!=next)
            {
                if(await Recover())continue;
                return 4;
            }
            var line=await next;
            if(line==null || line=="stop")return 0;
            if(line.Length>1500000)return 5;
            next=input.ReadLineAsync();
            if(!await Answer(line,output,next))return 0;
        }
    }

    static readonly Regex Tag=new(@"\A(?:vpn|v[0-9A-F]{64})\z");
    // The window asks one thing at a time, so a line that comes during an answer can only be «stop».
    async Task<bool> Answer(string line,StreamWriter output,Task early)
    {
        if(line=="state")
        {
            await output.WriteLineAsync("state "+JsonSerializer.Serialize(new WorkerState(Block.Active,restarts,native?.Process.Id??0,open==null||problem==null?open??problem:open+" "+problem)));
            return true;
        }
        if(line.StartsWith("delay ",StringComparison.Ordinal))
        {
            var tags=line[6..].Split(' ');
            var values=new int?[tags.Length];
            if(engine!=null && tags.Length<=32 && tags.All(t=>Tag.IsMatch(t)))
            {
                var measure=board.Delays(tags);
                // Servers that are silent for seconds must not hold up switching off.
                if(await Task.WhenAny(measure,early)!=measure)return true;
                values=await measure;
            }
            await output.WriteLineAsync("delay "+JsonSerializer.Serialize(values));
            return true;
        }
        if(line=="connections")
        {
            await output.WriteLineAsync("connections "+JsonSerializer.Serialize(engine==null?[]:await board.Connections()));
            return true;
        }
        bool untouched=true,rebuild=false;
        string? changedJson=null,oldStrategy=current?.DpiStrategy;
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
                if(Taken(native.Process.Id))throw new InvalidOperationException(Zapret.Conflict);
                if(previous==null || !candidate.NativeArgs.SequenceEqual(previous.NativeArgs))
                {
                    untouched=false;
                    native.Dispose();native=null;
                    await StartFilter(candidate);
                }
                previous=candidate;
                await output.WriteLineAsync("ok "+native!.Process.Id);
                return true;
            }
            var r=JsonSerializer.Deserialize<Request>(line) ?? throw new InvalidDataException("Пустой профиль.");
            // One zapret build for the whole life of the worker. The checksum only
            // names a folder; its files are verified here again.
            if(!chosen){Zapret.Use(r.Zapret==null?null:ZapretPackage.Open(EngineStore.Folder,r.Zapret));chosen=true;}
            else if(r.Zapret!=Zapret.Package?.Sha)throw new InvalidOperationException("Версия zapret изменилась. Выключи и снова включи правила.");
            var plan=EnginePlan.Create(r.Plan);
            var json=plan.Tunnel?Configure(r,plan,board):null;
            if(json!=null)await Engines.Check(json);
            bool keep=engine is {Exited:false} && json!=null && activeJson!=null && Switchboard.Compatible(activeJson,json);
            bool sameFilter=previous!=null && previous.NativeArgs.SequenceEqual(plan.NativeArgs)
                && previous.Tunnel==plan.Tunnel && (!plan.Tunnel || keep);
            // zapret has failed under the same rules. That must not keep the VPN from moving to a living server.
            bool later=sameFilter && keep && native==null;
            if(plan.Native && !later && Taken(native?.Process.Id??0))throw new InvalidOperationException(Zapret.Conflict);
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
                // A restart of a working tunnel must not open the direct way for a moment.
                if(previous!=null && json!=null && Guarded(r.Plan,plan))Protect();
                await Shutdown();
                if(json!=null)await StartCore(json);
            }
            if(!sameFilter){native?.Dispose();native=null;}
            if(plan.Native && native==null && !later)await StartFilter(plan);
            activeJson=json;previous=plan;
            current=r.Plan;
            core.Reset();filter.Reset();
            if(!Guarded(current,previous))open=null;
            if(json==null)lost=false;
            if(!lost){Block.Release();problem=null;}
            await output.WriteLineAsync("ok "+(native?.Process.Id??0));
            return true;
        }
        catch(Exception e)
        {
            string reason=Engines.Brief(e.Message).ReplaceLineEndings(" ");
            if(previous!=null && current!=null)
            {
                if(oldStrategy!=null)current.DpiStrategy=oldStrategy;
                if(untouched || e is Switchboard.Unchanged)
                {
                    await output.WriteLineAsync("unchanged "+reason);
                    return true;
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
                    // The new core has already opened the way out.
                    if(rebuild && Guarded(current,previous))Protect();
                    if(rebuild)await Shutdown();
                    if(previous.Tunnel && engine==null && activeJson!=null)await StartCore(activeJson);
                    if(previous.Native && native==null)
                        try{await StartFilter(previous);}
                        catch(Exception x) when(engine is {Exited:false}){FilterFailed(Engines.Brief(x.Message));}
                    if(previous.Tunnel==(engine!=null) && (previous.Tunnel || previous.Native==(native!=null)))
                    {
                        Block.Release();
                        await output.WriteLineAsync("restored "+(native?.Process.Id??0));
                        return true;
                    }
                }
                catch{}
                if(Guarded(current,previous))
                {
                    // Neither the new rules nor the old ones start. The way out stays closed until
                    // the user turns the rules off or the core comes back.
                    Protect();
                    engine?.Dispose();engine=null;
                    lost=true;core.Reset();core.Failed(Pause);filter.Reset();problem="Движок VPN не запускается. "+reason;
                    await output.WriteLineAsync("held "+reason);
                    return true;
                }
            }
            await output.WriteLineAsync("error "+reason);
            return false;
        }
    }

    internal async Task Finish()
    {
        try{await Shutdown();}finally{Block.Release();}
    }
    public void Dispose()
    {
        native?.Dispose();native=null;engine?.Dispose();engine=null;Block.Dispose();
    }
}
