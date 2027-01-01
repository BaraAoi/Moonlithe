using Moonlithe;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Tests
{
    sealed class FakeBlock : ILeakBlock
    {
        internal readonly List<string> Log=[];
        public bool Active {get;private set;}
        // As with the firewall service of Windows switched off.
        internal bool Broken;
        public void Engage(){if(Broken)throw new System.ComponentModel.Win32Exception(1062);if(!Active)Log.Add("closed");Active=true;}
        public void Release(){if(Active)Log.Add("open");Active=false;}
        public void Dispose()=>Release();
    }

    // Logic of the replacement, without a network.
    static void FailoverRules()
    {
        var sub=DemoWorld() with {Active=true};
        sub=sub.WithPing(new PingReport(DateTimeOffset.UtcNow,false,Enumerable.Range(0,sub.Nodes.Count).Select(i=>(int?)(40+i)).ToArray()));
        var plan=new Profile{Default=Route.Vpn,Node=sub.Nodes[0]};
        foreach(var (key,node,_) in sub.Named())plan.Pins[key]=node;
        string Key(int i)=>Profile.NodeKey(sub.Nodes[i]);
        Check(Failover.Candidates(sub,plan).Length==sub.Nodes.Count-1 && !Failover.Candidates(sub,plan).Contains(0) && Failover.Candidates(sub,plan)[0]==1,"the nearest servers come first, the lost one does not");
        Check(Failover.Candidates(sub with {Automatic=false},plan).Length==0,"a server chosen by hand is never replaced");
        string home=Countries.Of(sub.Nodes[3]).Code;
        var local=sub with {Area=home};
        Check(Failover.Candidates(local,plan).Length>0 && Failover.Candidates(local,plan).All(i=>Countries.Of(sub.Nodes[i]).Code==home),"the replacement stays in the chosen country");
        plan.Pins.Remove(Key(1));
        Check(Failover.Candidates(sub,plan)[0]==2,"a server the tunnel does not hold is not offered");
        plan.Pins[Key(1)]=sub.Nodes[1];
        int asked=0;
        Task<int?[]> Answer(string[] tags,Func<string,int?> ms){asked++;return Task.FromResult(tags.Select(ms).ToArray());}
        var next=Failover.Find(sub,plan,t=>Answer(t,x=>x=="v"+Key(4)?90:x=="v"+Key(2)?120:null)).Result.Next;
        Check(next?.Index==4 && next.Ping!.Ms[0]==null && next.Ping.Ms[1]==null && next.Ping.Ms[4]==90 && next.Best==4 && next.Ping.Recheck,"the fastest of those that answer is taken and the silent ones are remembered");
        next!.Validate();
        asked=0;
        Check(Failover.Find(sub,plan,t=>Answer(t,_=>null)).Result is {Next:null,Back:false} && asked==Math.Min(Failover.Batches,(sub.Nodes.Count-1+Failover.Batch-1)/Failover.Batch),"nobody answers: the server stays, it is the network");
        asked=0;
        Check(Failover.Find(sub,plan,t=>Answer(t,x=>x=="v"+Key(20)?70:null)).Result.Next?.Index==20 && asked==2,"the search goes on in the next group");
        asked=0;
        Check(Failover.Find(sub,plan,t=>Answer(t,_=>80)).Result is {Next:null,Back:true} && asked==1,"the network is back and so is the server: nothing is switched");
        Check(Failover.Fastest(sub,plan,Failover.Candidates(sub,plan,true),t=>Answer(t,x=>x=="v"+Key(0)?30:60)).Result?.Index==0,"a choice by hand may keep the server in use");
        var several=Two(sub) with {Only=0};several.Validate();
        var wide=new Profile{Default=Route.Vpn,Node=several.Nodes[0]};foreach(var (key,node,_) in several.Named())wide.Pins[key]=node;
        Check(Failover.Candidates(several,wide).All(i=>several.PartOf(i)==0),"the replacement stays in the chosen subscription");
    }

    // Two servers on this computer and a worker in this process: a real core, a loopback listener instead of
    // the tunnel and a recorded block. Servers lead the test address to a site here and the rest to the Internet,
    // because the core checks the certificate of the site it measures with.
    sealed class Rig : IDisposable
    {
        internal readonly FakeBlock Block=new();
        internal readonly int Input=Engines.FreePort();
        internal readonly List<ManagedChild> Servers=[];
        internal VpnNode[] Nodes=[];
        internal int[] Ports=[];
        internal bool Online=true;
        internal Worker Worker=null!;
        internal Task<int> Life=null!;
        // In place of zapret, which needs administrator rights.
        internal Func<EnginePlan,Task<ManagedChild>> Filter=_=>throw new InvalidOperationException("no zapret in this check");
        internal Action<Profile>? Asked;
        // The worker is gone in the middle of its work, for the window as if its process had ended.
        internal Action Cut=()=>{};
        internal AnonymousPipeServerStream ToWorker=new(PipeDirection.Out),FromWorker=new(PipeDirection.In);
        readonly CancellationTokenSource stop=new();
        readonly TcpListener origin=new(IPAddress.Loopback,0);
        string there="192.0.2.1";
        X509Certificate2 certificate=null!;

        internal static Task<Rig> Start(params string[] names)=>Start(1.5,names);
        internal static async Task<Rig> Start(double pause,params string[] names)
        {
            var rig=new Rig();await rig.Open(pause,names);return rig;
        }
        async Task Open(double pause,string[] names)
        {
            using var rsa=RSA.Create(2048);
            var request=new CertificateRequest("CN=check.example.org",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            using var made=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddHours(1));
            certificate=X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12),null);
            origin.Start();_=Serve();
            var measured=new Uri(PingTest.Target);
            try
            {
                there=(await Dns.GetHostAddressesAsync(measured.Host,AddressFamily.InterNetwork))[0].ToString();
                using var client=new System.Net.Http.HttpClient{Timeout=TimeSpan.FromSeconds(6)};using var answer=await client.GetAsync(measured);
            }
            catch(Exception e) when(e is System.Net.Http.HttpRequestException or OperationCanceledException or SocketException){Online=false;Console.WriteLine("No network: the measurements are skipped.");}
            Ports=names.Select(_=>Engines.FreePort()).ToArray();
            foreach(int port in Ports)Servers.Add(await Engines.StartCore(Server(port)));
            Nodes=Ports.Select((p,i)=>SubscriptionParser.Parse($"socks://{Convert.ToBase64String("user:secret"u8)}@s{i}.example.org:{p}#{Uri.EscapeDataString(names[i])}").Selected).ToArray();
            Worker=new Worker{Block=Block,Pause=TimeSpan.FromSeconds(pause),Filter=p=>Filter(p),Taken=_=>false,Configure=(r,plan,board)=>{
                Asked?.Invoke(r.Plan);
                var json=JsonNode.Parse(Routing.Build(plan.Tun,r.Port,Input,board,r.GentlePort,r.Relay))!;
                foreach(var o in json["outbounds"]!.AsArray().Where(o=>o!["type"]!.GetValue<string>()=="socks" && o["tag"]!.GetValue<string>() is not ("dpi" or "gentle")))o!["server"]="127.0.0.1";
                return json.ToJsonString();
            }};
            var workerIn=new AnonymousPipeClientStream(PipeDirection.In,ToWorker.ClientSafePipeHandle);
            var workerOut=new AnonymousPipeClientStream(PipeDirection.Out,FromWorker.ClientSafePipeHandle);
            Cut=workerOut.Dispose;
            Life=Task.Run(()=>Worker.Run(new StreamReader(workerIn),new StreamWriter(workerOut){AutoFlush=true}));
        }
        string Server(int listen)=>JsonSerializer.Serialize(new{log=new{level="info"},outbounds=new[]{new{type="direct",tag="local"}},
            inbounds=new[]{new{type="socks",tag="in",listen="127.0.0.1",listen_port=listen,users=new[]{new{username="user",password="secret"}}}},
            route=new{rules=new object[]{new{ip_cidr=new[]{"192.0.2.0/24"},action="route",outbound="local",override_address="127.0.0.1",override_port=((IPEndPoint)origin.LocalEndpoint).Port},
                new{domain=new[]{new Uri(PingTest.Target).Host},action="route",outbound="local",override_address=there}}}});
        internal async Task Again(int i){Servers[i].Dispose();Servers[i]=await Engines.StartCore(Server(Ports[i]));}
        async Task Serve()
        {
            while(!stop.IsCancellationRequested)
            {
                TcpClient client;
                try{client=await origin.AcceptTcpClientAsync(stop.Token);}catch(Exception e) when(e is OperationCanceledException or SocketException or ObjectDisposedException){return;}
                _=Task.Run(async ()=>{
                    using(client)
                        try
                        {
                            using var tls=new SslStream(client.GetStream());
                            await tls.AuthenticateAsServerAsync(certificate);
                            var buffer=new byte[4096];
                            while(await tls.ReadAsync(buffer)>0)await tls.WriteAsync("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
                        }catch(Exception e) when(e is IOException or System.Security.Authentication.AuthenticationException or SocketException){}
                });
            }
        }
        internal Profile Plan(params Rule[] rules)
        {
            var plan=new Profile{Node=Nodes[0],Rules=[..rules]};
            foreach(var n in Nodes)plan.Pins[Profile.NodeKey(n)]=n;
            return plan;
        }
        internal async Task<SslStream> Connect()
        {
            using var limit=new CancellationTokenSource(6000);
            var client=new TcpClient();await client.ConnectAsync(IPAddress.Loopback,Input,limit.Token);
            var stream=client.GetStream();var reply=new byte[10];
            await stream.WriteAsync(new byte[]{5,1,0},limit.Token);await stream.ReadExactlyAsync(reply.AsMemory(0,2),limit.Token);
            await stream.WriteAsync(new byte[]{5,1,0,1,192,0,2,90,1,187},limit.Token);await stream.ReadExactlyAsync(reply,limit.Token);
            if(reply[1]!=0)throw new IOException("refused");
            var tls=new SslStream(stream,false,(_,_,_,_)=>true);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions{TargetHost="check.example.org"},limit.Token);
            await tls.WriteAsync("GET / HTTP/1.1\r\nHost: check.example.org\r\n\r\n"u8.ToArray(),limit.Token);
            return await tls.ReadAsync(new byte[64],limit.Token)>0?tls:throw new IOException("closed");
        }
        internal async Task<bool> Reaches()
        {
            try{using var open=await Connect();return true;}
            catch(Exception e) when(e is IOException or OperationCanceledException or SocketException or System.Security.Authentication.AuthenticationException){return false;}
        }
        // The second death in a row makes the worker wait before the next start.
        internal void KillCoreWhenBack()=>_=Task.Run(async ()=>{for(int i=0;i<200;i++){if(Worker.EnginePid!=0){try{KillCore();}catch(ArgumentException){}return;}await Task.Delay(10);}});
        internal void KillCore(){using var core=System.Diagnostics.Process.GetProcessById(Worker.EnginePid);core.Kill();}
        public void Dispose()
        {
            stop.Cancel();origin.Stop();
            Worker?.Finish().GetAwaiter().GetResult();Worker?.Dispose();
            foreach(var s in Servers)s.Dispose();
            ToWorker.Dispose();FromWorker.Dispose();certificate?.Dispose();
        }
    }

    // The worker itself: what it does when the core dies, when servers go silent and when rules change.
    static async Task WorkerRecovery()
    {
        using var rig=await Rig.Start("S0","S1");
        var (worker,block,nodes)=(rig.Worker,rig.Block,rig.Nodes);
        using var say=new StreamWriter(rig.ToWorker){AutoFlush=true};using var hear=new StreamReader(rig.FromWorker);
        async Task<string> Ask(string line){await say.WriteLineAsync(line);return await hear.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25))??"";}
        async Task<WorkerState> State()=>JsonSerializer.Deserialize<WorkerState>((await Ask("state"))[6..])!;
        async Task<WorkerState> Until(Func<WorkerState,bool> wanted,string label)
        {
            WorkerState last=null!;
            for(int i=0;i<80;i++){last=await State();if(wanted(last)){Check(true,label);return last;}await Task.Delay(100);}
            throw new Exception("FAILED: "+label+" · "+last);
        }
        var plan=rig.Plan(Rule.Create("Site","192.0.2.90",Route.Vpn));plan.LeakGuard=true;
        string Send(Profile p)=>JsonSerializer.Serialize(new Request(p,0));
        try
        {
            Check((await Ask(Send(plan))).StartsWith("ok "),"the worker starts a tunnel");
            int first=worker.EnginePid;
            Check(first>0 && block.Log.Count==0,"nothing is closed while all is well");
            async Task<int?[]> Delay(params string[] tags)=>JsonSerializer.Deserialize<int?[]>((await Ask("delay "+string.Join(' ',tags)))[6..])!;
            Check((await Delay("vpn","nobody")).All(x=>x==null),"unknown names are not passed to the core");
            string Tag(int i)=>"v"+Profile.NodeKey(nodes[i]);
            var times=await Delay("vpn",Tag(0),Tag(1));
            Check(times.Length==3 && (!rig.Online || times.All(x=>x>0)),"the running core measures its servers: "+string.Join(", ",times));
            using(var held=await rig.Connect())
            {
                var now=JsonSerializer.Deserialize<Connection[]>((await Ask("connections"))[12..])!;
                Check(now.Length==1 && now[0].Way==Tag(0) && now[0].Address=="192.0.2.90" && now[0].Port==443 && !now[0].Udp && now[0].Up>0 && now[0].Down>0,
                    "an open connection is listed with its server: "+string.Join(" ",now.Select(c=>c.Way[..5]+" "+c.Host+" "+c.Address+" "+c.App)));
                Check(now[0].Host=="check.example.org" && now[0].App.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)==(now[0].App!="") && now[0].Mode(plan)==Route.Vpn,"its name comes from the handshake");
            }

            rig.KillCore();
            var state=await Until(s=>s.Restarts==1 && !s.Blocked,"a core that has died is started again");
            Check(worker.EnginePid>0 && worker.EnginePid!=first && string.Join(' ',block.Log)=="closed open","the way out is closed for that time only");
            // Killed again at once: a pause, and the block holds.
            rig.KillCore();
            await Until(s=>s.Blocked,"closed again during the pause");
            Check(worker.EnginePid==0 && !System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(x=>x.Port==rig.Input),"nothing passes while it is closed");
            await Until(s=>s.Restarts==2 && !s.Blocked,"and open after the second start");
            Check(await rig.Reaches(),"traffic flows again through the same server");
            await Task.Delay(1600);

            // The other server, without a restart of the core.
            int same=worker.EnginePid;
            var moved=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(plan))!;moved.Node=nodes[1];
            rig.Servers[0].Dispose();
            Check(!await rig.Reaches(),"the first server is gone");
            times=await Delay("vpn",Tag(0),Tag(1));
            Check(times[0]==null && times[1]==null && (!rig.Online || times[2]>0),"only the living server answers");
            Check((await Ask(Send(moved))).StartsWith("ok ") && worker.EnginePid==same,"another server without a restart");
            Check(await rig.Reaches(),"traffic flows through the second server");
            rig.KillCore();
            await Until(s=>s.Restarts==3 && !s.Blocked,"started again");
            Check(await rig.Reaches(),"after a restart the second server is still in use");
            await Task.Delay(1600);

            // Rules the core refuses: the tunnel stays as it was.
            block.Log.Clear();
            var wrong=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(moved))!;wrong.Rules[0].ServerId=new string('A',64);
            Check((await Ask(Send(wrong))).StartsWith("unchanged ") && await rig.Reaches(),"refused rules change nothing");
            // A change that needs a new core does not open the direct way in between.
            var wider=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(moved))!;wider.Rules.Add(Rule.Create("More","192.0.2.91",Route.Vpn));
            Check((await Ask(Send(wider))).StartsWith("ok ") && string.Join(' ',block.Log)=="closed open","closed while the core is replaced");

            // Without leak protection the core still comes back, nothing is closed.
            block.Log.Clear();
            var open=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(wider))!;open.LeakGuard=false;
            Check((await Ask(Send(open))).StartsWith("ok "),"protection can be turned off on the fly");
            await Task.Delay(1600);
            rig.KillCore();
            await Until(s=>s.Restarts==4,"the core comes back without protection too");
            Check(block.Log.Count==0 && !worker.Block.Active,"and nothing was closed");
            var list=JsonSerializer.Deserialize<Connection[]>((await Ask("connections"))[12..])!;
            Check(list.Length==0||list.All(c=>c.Way!=""),"the list of connections is readable");
            // A server that takes connections and says nothing.
            var silent=new TcpListener(IPAddress.Loopback,rig.Ports[0]);silent.Start();
            await say.WriteLineAsync("delay "+Tag(0));await Task.Delay(400);
            var asked=System.Diagnostics.Stopwatch.StartNew();
            await say.WriteLineAsync("stop");
            Check(await rig.Life.WaitAsync(TimeSpan.FromSeconds(10))==0 && asked.ElapsedMilliseconds<3000,$"the worker ends on request, also while a server is silent: {asked.ElapsedMilliseconds} ms");
            silent.Stop();
        }
        finally{await worker.Finish();}
        Check(!block.Active,"nothing stays closed after the worker");
    }

    // What the running core says about its servers and connections.
    static void LiveQueries()
    {
        var seen=new SystemConnections();
        Console.WriteLine($"{SystemConnections.Tcp().Count} connections of Windows, {SystemConnections.Names().Count} names");
        using var self=System.Diagnostics.Process.GetCurrentProcess();
        // Something to read: the names of the hosts file and of answers land in the same cache.
        foreach(string host in new[]{"example.org","www.iana.org","localhost"})try{Dns.GetHostAddresses(host);}catch(SocketException){}
        Console.WriteLine($"{SystemConnections.Names().Count} names after three questions");
        for(int i=0;i<30;i++)SystemConnections.Names();
        self.Refresh();long start=self.PrivateMemorySize64;
        for(int i=0;i<150;i++)SystemConnections.Names();
        self.Refresh();long grown=(self.PrivateMemorySize64-start)/1024;
        Check(grown<6000,$"reading the DNS cache does not leak, {grown} KB after 150 times");
        var list=seen.Read();
        Check(list.All(c=>c.Port is >0 and <65536 && IPAddress.TryParse(c.Address,out _) && c.Way=="direct"),"connections of Windows have an address and a port");
        Console.WriteLine($"{list.Length} outside, {list.Count(c=>c.Host!="")} with a name, {list.Count(c=>c.App!="")} with a program");
        // The block needs administrator rights. Without them Windows must refuse it cleanly.
        using var block=new LeakBlock();
        string answer;
        try{block.Engage();answer="closed";}catch(System.ComponentModel.Win32Exception e){answer="refused 0x"+e.NativeErrorCode.ToString("X");}
        Console.WriteLine("block: "+answer);
        Check(System.Runtime.InteropServices.Marshal.SizeOf<LeakBlock.Filter>()==200 && System.Runtime.InteropServices.Marshal.SizeOf<LeakBlock.Condition>()==40
            && System.Runtime.InteropServices.Marshal.SizeOf<LeakBlock.SessionInfo>()==72 && System.Runtime.InteropServices.Marshal.OffsetOf<LeakBlock.Filter>("Conditions")==120
            && System.Runtime.InteropServices.Marshal.OffsetOf<LeakBlock.Filter>("Action")==128 && System.Runtime.InteropServices.Marshal.OffsetOf<LeakBlock.Filter>("Effective")==184,"the structures match fwpmtypes.h");
    }
}
