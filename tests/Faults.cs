using Moonlithe;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using Application=System.Windows.Application;

// What breaks when something else is already broken. Found by an independent review.
internal static partial class Tests
{
    sealed class Talk(Rig rig) : IDisposable
    {
        readonly StreamWriter say=new(rig.ToWorker){AutoFlush=true};
        readonly StreamReader hear=new(rig.FromWorker);
        internal async Task<string> Ask(string line){await say.WriteLineAsync(line);return await hear.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25))??"";}
        internal Task<string> Send(Profile p)=>Ask(JsonSerializer.Serialize(new Request(p,0)));
        internal async Task<WorkerState> State()=>JsonSerializer.Deserialize<WorkerState>((await Ask("state"))[6..])!;
        internal async Task<WorkerState> Until(Func<WorkerState,bool> wanted,string label)
        {
            WorkerState last=null!;
            for(int i=0;i<200;i++){last=await State();if(wanted(last)){Check(true,label);return last;}await Task.Delay(50);}
            throw new Exception("FAILED: "+label+" · "+last);
        }
        internal Task Stop()=>say.WriteLineAsync("stop");
        public void Dispose(){say.Dispose();hear.Dispose();}
    }
    // Stands for winws2: lives for the given time.
    static Task<ManagedChild> Stand(double seconds)=>Task.FromResult(new ManagedChild(Process.Start(new ProcessStartInfo("ping.exe",seconds<1?"-n 1 127.0.0.1":$"-n {seconds+1} 127.0.0.1")
        {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true})!));
    static Profile Two(Rig rig,bool guard=true)
    {
        var plan=rig.Plan(Rule.Create("Site","192.0.2.90",Route.Vpn),Rule.Create("Video","video.example.org",Route.Dpi));
        plan.LeakGuard=guard;return plan;
    }
    static Profile With(Profile p,params Rule[] more)
    {
        var copy=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(p))!;copy.Rules.AddRange(more);return copy;
    }

    static async Task WorkerFaults()
    {
        using var rig=await Rig.Start(.5,"S0","S1");
        var (worker,block)=(rig.Worker,rig.Block);
        using var talk=new Talk(rig);
        bool fails=false;int starts=0;
        rig.Filter=_=>{starts++;return fails?throw new InvalidOperationException("WinDivert"):Stand(60);};
        try
        {
            var plan=Two(rig);
            string answer=await talk.Send(plan);
            Check(answer.StartsWith("ok ") && answer!="ok 0" && starts==1,"VPN and zapret start together: "+answer);

            // The new core works, zapret does not: back to the old rules without a way past the VPN.
            var wider=With(plan,Rule.Create("More","192.0.2.91",Route.Vpn),Rule.Create("Chat","chat.example.org",Route.Dpi));
            block.Log.Clear();int before=starts;
            rig.Filter=p=>{starts++;return p.NativeArgs.Any(a=>a.Contains("chat.example.org")) || starts==before+1?throw new InvalidOperationException("WinDivert"):Stand(60);};
            answer=await talk.Send(wider);
            Check(answer.StartsWith("restored ") && answer!="restored 0","the old rules are back: "+answer);
            Check(string.Join(' ',block.Log)=="closed open closed open" && !block.Active,"closed on the way there and on the way back: "+string.Join(' ',block.Log));
            Check(await rig.Reaches(),"the VPN works after that");

            // zapret does not return at all: the VPN stays, zapret is tried again.
            fails=true;rig.Filter=_=>{starts++;return fails?throw new InvalidOperationException("WinDivert"):Stand(60);};
            answer=await talk.Send(wider);
            int core=worker.EnginePid;
            Check(answer=="restored 0" && core!=0 && await rig.Reaches(),"the VPN does not go down with zapret: "+answer);
            var state=await talk.State();
            Check(state.Problem?.Contains("zapret")==true && !state.Blocked,"and that is said: "+state.Problem);
            // A dead server can still be left in the meantime.
            var moved=With(plan);moved.Node=rig.Nodes[1];
            answer=await talk.Send(moved);
            Check(answer=="ok 0" && worker.EnginePid==core && await rig.Reaches(),"another server without zapret: "+answer);
            fails=false;
            state=await talk.Until(s=>s.Native!=0,"zapret is back by itself");
            Check(state.Problem==null && worker.EnginePid==core,"the message goes away, the VPN was not touched");

            // Neither the new rules nor the old ones start: something else sits on the port.
            await Task.Delay(600);
            using(var gone=new CancellationTokenSource())
            {
                TcpListener? thief=null;
                rig.Filter=p=>{
                    if(gone.IsCancellationRequested){starts++;return Stand(60);}
                    _=Task.Run(async ()=>{
                        while(!gone.IsCancellationRequested)
                            try{var l=new TcpListener(IPAddress.Loopback,rig.Input){ExclusiveAddressUse=true};l.Start();thief=l;return;}catch(SocketException){await Task.Delay(1);}
                    });
                    throw new InvalidOperationException("WinDivert");
                };
                answer=await talk.Send(With(moved,Rule.Create("More","192.0.2.91",Route.Vpn),Rule.Create("Chat","chat.example.org",Route.Dpi)));
                Check(answer.StartsWith("held ") && block.Active && thief!=null,"closed when nothing starts: "+answer);
                gone.Cancel();thief!.Stop();
            }
            state=await talk.Until(s=>!s.Blocked && s.Native!=0,"the core comes back together with zapret");
            Check(state.Problem==null && await rig.Reaches(),"and the VPN works");

            // The new core has another adapter, zapret must learn about it.
            await Task.Delay(600);
            int old=state.Native;
            rig.KillCore();
            state=await talk.Until(s=>s.Native!=0 && s.Native!=old && !s.Blocked,"zapret is started again after the core");
            bool lives=true;try{using var gone=Process.GetProcessById(old);lives=!gone.HasExited;}catch(ArgumentException){lives=false;}
            Check(!lives,"the old one is not left behind");

            // The block itself does not work. A core that comes back does not hide it.
            await Task.Delay(600);
            block.Broken=true;rig.KillCore();
            int count=state.Restarts;
            state=await talk.Until(s=>s.Restarts>count && s.Native!=0,"without the block the core comes back as well");
            Check(state.Problem?.Contains("Защита от утечки не работает")==true && !state.Blocked,"the failed protection stays visible: "+state.Problem);
            block.Broken=false;await Task.Delay(600);rig.KillCore();
            await talk.Until(s=>s.Problem==null && s.Native!=0 && s.Restarts>state.Restarts,"until it works again");
            await talk.Stop();
            Check(await rig.Life.WaitAsync(TimeSpan.FromSeconds(10))==0,"the worker ends on request");
        }
        finally{await worker.Finish();}
    }

    // Modules that start and die at once, again and again.
    static async Task WorkerCrashes()
    {
        await Task.WhenAll(Task.Run(Open),Task.Run(Closed),Task.Run(FilterDies));

        // Kills every core that starts. The times are those between its starts.
        static async Task<List<double>> Hunt(Rig rig,int times)
        {
            var clock=Stopwatch.StartNew();var list=new List<double>();int last=0;
            while(list.Count<times && clock.Elapsed.TotalSeconds<25 && !rig.Life.IsCompleted)
            {
                int now=rig.Worker.EnginePid;
                if(now!=0 && now!=last)
                {
                    last=now;list.Add(clock.Elapsed.TotalSeconds);
                    try{rig.KillCore();}catch(ArgumentException){}
                }
                await Task.Delay(10);
            }
            return list;
        }
        static async Task Open()
        {
            using var rig=await Rig.Start(1,"S0");using var talk=new Talk(rig);
            Check((await talk.Send(rig.Plan(Rule.Create("Site","192.0.2.90",Route.Vpn)))).StartsWith("ok "),"a tunnel without protection");
            await Task.Delay(1200);
            var times=await Hunt(rig,9);
            Check(await rig.Life.WaitAsync(TimeSpan.FromSeconds(10))==4 && times.Count==4,$"without protection the rules go off after three crashes: {times.Count} starts");
        }
        static async Task Closed()
        {
            using var rig=await Rig.Start(1,"S0");using var talk=new Talk(rig);
            var plan=rig.Plan(Rule.Create("Site","192.0.2.90",Route.Vpn));plan.LeakGuard=true;
            Check((await talk.Send(plan)).StartsWith("ok "),"a tunnel with protection");
            await Task.Delay(1200);
            var t=await Hunt(rig,5);
            Check(t.Count==5 && t[1]-t[0]<1.5 && t[2]-t[1]>=1 && t[3]-t[2]>=2 && t[4]-t[3]>=3,"the pauses grow: "+string.Join(", ",t.Zip(t.Skip(1),(a,b)=>$"{b-a:0.0}")));
            var state=await talk.Until(s=>s.Blocked,"closed between the starts");
            await talk.Until(s=>!s.Blocked,"and it is still trying");
        }
        static async Task FilterDies()
        {
            using var rig=await Rig.Start(1,"S0");using var talk=new Talk(rig);
            int starts=0;rig.Filter=_=>{starts++;return Stand(0);};
            Check((await talk.Send(Two(rig))).StartsWith("ok "),"zapret that dies at once");
            int core=rig.Worker.EnginePid;
            await Task.Delay(6000);
            var state=await talk.State();
            Check(starts==3 && state.Native==0 && state.Problem?.Contains("zapret останавливается")==true,$"is given up after {starts} starts: "+state.Problem);
            Check(rig.Worker.EnginePid==core && await rig.Reaches(),"and the VPN goes on");
        }
    }

    // The worker is lost in the middle of a switch: the window must not go on saying that the rules are on.
    static void WindowLost()
    {
        var app=Application.Current??new App();if(app is App own)own.InitializeComponent();
        var frame=new System.Windows.Threading.DispatcherFrame();
        Exception? failed=null;
        app.Dispatcher.InvokeAsync(async ()=>{try{await Run(false);await Run(true);}catch(Exception e){failed=e;}finally{frame.Continue=false;}});
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        if(failed!=null)throw failed;

        static async Task Run(bool tray)
        {
            using var rig=await Task.Run(()=>Rig.Start("Амстердам","Токио"));
            if(!rig.Online)return;
            var state=new Settings{PresetVersion=2,Rules=[Rule.Create("Site","192.0.2.90",Route.Vpn)]};
            var w=new MainWindow(state,true,new EngineStore(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N")))){session=new Session{Local=(rig.FromWorker,rig.ToWorker)}};
            w.subscription=new Subscription{Title="Тест",Nodes=[..rig.Nodes],Active=true,Automatic=true,Ping=new PingReport(DateTimeOffset.UtcNow,false,[40,90])};
            await w.session.Apply(rig.Plan(state.Rules[0].CheckedCopy()));
            await w.Pulse();
            Check(w.HeroTitle.Text=="Правила включены","the rules are on");
            rig.Asked=_=>rig.Cut();
            if(tray)await w.PickCountry("");
            else
            {
                rig.Servers[0].Dispose();
                for(int i=0;i<3 && w.session.Active;i++){w.nextProbe=default;await w.Pulse();}
            }
            Check(!w.session.Active && w.HeroTitle.Text=="Правила выключены" && w.MiniStatus.Text=="Выключено","the window says that they are off");
            Check(w.NoticeText.Text.Contains("правила выключены"),"and why: "+w.NoticeText.Text);
        }
    }
}
