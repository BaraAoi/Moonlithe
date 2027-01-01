using Moonlithe;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

internal static partial class Tests
{
    // Written from README only, without reading the program: how servers and strategies are measured and chosen, and how engines
    // are downloaded.
    static class BlindChoice
    {
        internal static void Run()
        {
            PingOf().GetAwaiter().GetResult();KeptResults();AutomaticChoice();VideoCheck().GetAwaiter().GetResult();
            StrategyChecks().GetAwaiter().GetResult();ProbeChecks();DiscordLog();ReleaseLinks().GetAwaiter().GetResult();DownloadChecks();
            EngineChecks();TelegramChecks();ServerChecks();
        }
        const string Generate="https://www.gstatic.com/generate_204";
        static string Row<T>(IEnumerable<T> items)=>string.Join(' ',items.Select(x=>x?.ToString()??"-"));
        static void Same(string got,string expected,string label)=>Check(got==expected,got==expected?label:$"{label} [expected {expected}, got {got}]");
        static void Wait(Task work)=>work.GetAwaiter().GetResult();
        static Subscription Links(params string[] links)=>SubscriptionParser.Parse(string.Join('\n',links));
        static Subscription Measured(Subscription s,string area,int? only,params int?[] ms)=>(s with{Automatic=true,Area=area,Only=only}).WithPing(new(DateTimeOffset.UtcNow,false,ms));
        sealed class Seen:IProgress<PingResult>{internal readonly List<PingResult> All=[];public void Report(PingResult value){lock(All)All.Add(value);}}

        static async Task PingOf()
        {
            // The slowest answer comes first, so the first, last, smallest, largest and mean value all differ from the median.
            int n=0;var net=new Fake(_=>{Thread.Sleep(new[]{1500,150,0}[Math.Min(n++,2)]);return Text("",204);});
            int? median=await PingTest.Sample(new HttpClient(net),default);
            Same(Row(net.Seen.Select(r=>r.Method+" "+r.RequestUri)),Row(Enumerable.Repeat("GET "+Generate,3)),"a server is measured with three requests to generate_204");
            Check(median is >=140 and <500,$"the ping is the median of three answers ({median})");
            foreach(int bad in new[]{0,1,2})foreach(int status in new[]{200,302,404,503})
            {
                int k=0;var client=new HttpClient(new Fake(_=>Text("",k++==bad?status:204)));
                int?[] one=await PingTest.Collect(1,(_,c)=>PingTest.Sample(client,c),null,default);
                Check(one is [null],$"HTTP {status} as answer {bad+1} of 3 leaves the server without a result");
            }
            // Every server is measured once, a broken one does not spoil its neighbours.
            int[] asked=new int[70];var seen=new Seen();
            int?[] all=await PingTest.Collect(70,(i,_)=>{Interlocked.Increment(ref asked[i]);return i%7==3?PingTest.Sample(new HttpClient(new Fake(_=>throw new HttpRequestException("down"))),
                default):Task.FromResult<int?>(i+1);},seen,default);
            Check(asked.All(x=>x==1),"every server of the list is measured exactly once");
            Check(all.Length==70&&all.Select((ms,i)=>ms==(i%7==3?null:i+1)).All(x=>x),"results stand at the index of their server, a failed one has none");
            Same(Row(seen.All.OrderBy(r=>r.Index).Select(r=>r.Index+":"+r.Milliseconds)),Row(all.Select((ms,i)=>i+":"+ms)),"progress reports the same results");
            using var stop=new CancellationTokenSource();bool cancelled=false;
            try{await PingTest.Collect(40,(i,c)=>{if(i==2)stop.Cancel();c.ThrowIfCancellationRequested();return Task.FromResult<int?>(5);},null,stop.Token);}catch(OperationCanceledException){cancelled=true;}
            Check(cancelled,"a cancelled test returns no half-finished results that could replace the old ones");
        }
        static void KeptResults()
        {
            var now=new DateTimeOffset(2026,7,10,12,0,0,TimeSpan.Zero);
            bool Fresh(double seconds,bool was,bool same=true)=>new PingReport(now.AddSeconds(-seconds),was,[10]).Fresh(same?was:!was,now);
            foreach(bool happ in new[]{false,true})
            {
                Check(Fresh(0,happ)&&Fresh(119.9,happ),$"results younger than two minutes count (Happ {happ})");
                Check(!Fresh(120,happ)&&!Fresh(120.1,happ)&&!Fresh(86400,happ),$"results of two minutes and older do not (Happ {happ})");
                Check(!Fresh(0,happ,false)&&!Fresh(60,happ,false),$"results measured in the other Happ state do not count (Happ {happ})");
                Check(!Fresh(-3600,happ)&&!Fresh(-86400,happ),$"results from the future after a clock change do not count (Happ {happ})");
            }
            var five=Sub("A","https://a.example.org/x","Швеция 1","Швеция 2","Франция 1","Франция 2","Швеция 3","Япония");
            var s=Measured(five,"",null,50,10,null,30,20,40);
            Same(Row(PingTest.Priority(s,false)),"1 4 3","a repeated start checks the three fastest servers");
            Same(Row(PingTest.Priority(s,true)),"","another Happ state starts the full test");
            Same(Row(PingTest.Priority(five with{Automatic=true},false).Concat(PingTest.Priority(five with{Automatic=true,Ping=new(DateTimeOffset.UtcNow,false,new int?[6])},false))),"",
                "the first start and a start without a single answer check the whole list");
            Same(Row(PingTest.Priority(Measured(five,"FR",null,50,10,null,30,20,40),false)),"3","a chosen country limits the repeated check, a server without an answer is not in it");
            Same(Row(PingTest.Priority(Measured(five,"SE",null,50,10,null,30,20,40),false)),"1 4 0","the three fastest servers of the chosen country");
            Same(Row(PingTest.Priority(Measured(five,"",null,null,7,null,null,9,null),false)),"1 4","fewer than three available servers");
            Subscription Aged(double seconds)=>(five with{Automatic=true}).WithPing(new(DateTimeOffset.UtcNow.AddSeconds(-seconds),false,[50,10,null,30,20,40]));
            Check(!Aged(60).NeedsPing(false)&&Aged(60).NeedsPing(true)&&Aged(125).NeedsPing(false)&&(five with{Automatic=true}).NeedsPing(false),"an automatic start measures again only without fresh results");
            Throws(()=>(five with{Automatic=true}).Choose(),"no measurement, no automatic start");
            Throws(()=>(five with{Automatic=true,Ping=new(DateTimeOffset.UtcNow,false,new int?[6])}).Choose(),"no successful measurement, no automatic start");
            // The manual choice stays, even when the chosen server is slow or silent.
            foreach(int hand in new[]{0,2})
            {
                var manual=(five with{Index=hand}).WithPing(new(DateTimeOffset.UtcNow,false,[50,10,null,30,20,40]));
                Check(manual.Index==hand&&!manual.Automatic&&manual.Choose().Host==five.Nodes[hand].Host&&manual.Ping!.Ms[1]==10,$"the manual choice {hand} survives a new test that is kept");
            }
            // A refresh may bring the same servers in another order.
            string a=SampleUri("Швеция","a.example.org"),b=SampleUri("Франция","b.example.org"),c=SampleUri("Япония","c.example.org"),d=SampleUri("Канада","d.example.org");
            var old=Measured(Links(a,b,c),"",null,30,10,20);var next=Links(d,c,a,b).PreserveSelection(old);
            Same(Row(next.Nodes.Select((x,i)=>x.Host[0]+":"+next.Ping?.Ms[i])),"d: c:20 a:30 b:10","after a refresh every result belongs to its server");
            Check(next.Automatic&&next.Selected.Host=="b.example.org","after a refresh the automatic choice is the same server");
            var hands=Links(d,c,a,b).PreserveSelection(Links(a,b,c) with{Index=2});
            Check(!hands.Automatic&&hands.Selected.Host=="c.example.org","after a refresh the manual choice is the same server");
            var moved=Links(SampleUri("Канада","n1.example.org"),SampleUri("Япония","n2.example.org"),SampleUri("Швеция","n3.example.org")).PreserveSelection(Links(a,b,c) with{Index=2});
            Check(moved.Selected.Host=="n2.example.org","the choice survives when the provider changes the addresses of its servers");
            next=Links(d,c,a,b).PreserveSelection(Measured(Links(a,b,c),"JP",null,30,10,20));
            Check(next.Area=="JP"&&next.Selected.Host=="c.example.org","the chosen country survives a refresh");
            Folder(path=>
            {
                new SubscriptionStore(path).Save(old);var back=new SubscriptionStore(path).Load()!;
                Check(Row(back.Ping!.Ms)=="30 10 20"&&back.Ping.Checked==old.Ping!.Checked&&back.Automatic&&back.Selected.Host=="b.example.org","results are stored together with the subscription");
            });
        }
        static void AutomaticChoice()
        {
            var a=Sub("A","https://a.example.org/x","Швеция","Франция","Германия");var b=Sub("B","https://b.example.org/x","Швеция","Япония");
            string Pick(Subscription s,string area,int? only,params int?[] ms){try{return Measured(s,area,only,ms).Choose().Host;}catch(InvalidDataException){return "refused";}}
            var both=a.Add(b);
            Check(both.Nodes.Count==5&&both.Selected.Host=="s0.a.example.org"&&!both.Automatic,"a new subscription stands beside the others and does not change the choice");
            Same(Pick(both,"",null,40,30,50,10,20),"s0.b.example.org","automatic choice takes the fastest server of all subscriptions");
            Same(Pick(both,"SE",null,10,5,5,40,5),"s0.a.example.org","a country works across all subscriptions");
            Same(Pick(both,"SE",null,40,5,5,10,5),"s0.b.example.org","a country takes its fastest server wherever it is");
            Same(Pick(both,"",0,40,30,50,10,20),"s1.a.example.org","automatic choice inside one subscription stays in it");
            Same(Pick(both,"SE",0,40,30,50,10,20),"s0.a.example.org","a country inside one subscription stays in it");
            Same(Pick(both,"SE",null,null,30,50,null,20),"refused","a country without answers is not replaced by another one");
            Same(Pick(both,"",1,40,30,50,null,null),"refused","a subscription without answers is not replaced by another one");
            Same(Pick(both,"",null,null,null,50,null,null),"s2.a.example.org","a server without an answer is never chosen");
            // Tariff: a subscription that ran out is not chosen automatically, one that runs out later is.
            var ended=a.Add(b with{Expires=DateTimeOffset.UtcNow.AddHours(-1)});var later=a.Add(b with{Expires=DateTimeOffset.UtcNow.AddHours(1)});
            Same(Pick(ended,"",null,40,30,50,10,20),"s1.a.example.org","an expired subscription is left out");
            Same(Pick(later,"",null,40,30,50,10,20),"s0.b.example.org","a subscription that expires later takes part");
            Same(Pick(ended,"SE",null,40,30,50,10,20),"s0.a.example.org","an expired subscription is left out of a country");
            Same(Pick(ended,"JP",null,40,30,50,10,20)+Pick(ended,"",1,40,30,50,10,20),"refusedrefused","only expired servers left, nothing is chosen");
            Same(Row(PingTest.Priority(Measured(ended,"",null,40,30,50,10,20),false)),"1 0 2","an expired subscription is left out of the repeated check");
            string hand;try{hand=(ended with{Index=3}).Choose().Host;}catch(InvalidDataException e){hand=e.Message;}
            Check(hand.Contains("B")&&!hand.Contains("example.org"),"a server of an expired subscription chosen by hand is refused, and the message names the subscription");
            // No encryption and no certificate check: marked and taken last, however fast they are.
            string Open(string host)=>$"vless://{Guid.NewGuid():D}@{host}:80?security=none&type=tcp#Швеция";
            string Blind(string host)=>Tls("Швеция",host).Replace("#","&allowInsecure=1#");
            var mixed=Links(Open("open.example.org"),Blind("blind.example.org"),SampleUri("Швеция","safe.example.org"),SampleUri("Франция","paris.example.org"));
            Same(Row(mixed.Nodes.Select(x=>x.Weak&&x.Warning!="")),"True True False False","servers without encryption or a certificate check are marked");
            Same(Pick(mixed,"",null,1,2,900,800),"paris.example.org","a protected server wins over faster unprotected ones");
            Same(Pick(mixed,"SE",null,1,2,900,800),"safe.example.org","the same inside a country");
            Same(Pick(mixed,"",null,2,2,2,null),"safe.example.org","a protected server wins a tie");
            Same(Pick(mixed,"",null,3,2,null,null),"blind.example.org","unprotected servers are the last resort, the fastest first");
            Same(Row(PingTest.Priority(Measured(mixed,"",null,1,2,900,800),false)),"3 2 0","unprotected servers are the last in the repeated check");
            Same(Pick(ended,"",null,40,null,40,10,20),"s0.a.example.org","a tie of equal servers keeps the order of the list");
        }
        static async Task VideoCheck()
        {
            const string standard="youtube.com, youtu.be, googlevideo.com, ytimg.com, youtube-nocookie.com";
            static Rule? Of(params Rule[] rules)=>PingTest.YouTubeRule(Plan(rules));
            var vpn=Rule.Create("Видео",Settings.YouTube,Route.Vpn);
            Check(Of(vpn)?.Name=="Видео","the standard YouTube rule through VPN gets its own check");
            Check(Of(Rule.Create("Видео",standard,Route.Vpn))!=null&&Of(Rule.Create("Видео","youtube.com, ytimg.com",Route.Vpn))!=null,"so does a part of the standard set with both checked addresses");
            Check(Of(Rule.Create("Видео",Settings.YouTube,Route.Dpi))==null&&Of(Rule.Create("Видео",Settings.YouTube,Route.Direct))==null,"no check outside the VPN mode");
            Check(Of(Rule.Create("Видео","youtube.com, googlevideo.com",Route.Vpn))==null&&Of(Rule.Create("Видео","ytimg.com, googlevideo.com",Route.Vpn))==null,"no check when one of the two addresses is not in the rule");
            Check(Of(Rule.Create("Видео","youtube.com",Route.Vpn),Rule.Create("Превью","ytimg.com",Route.Vpn))==null,"no check when two rules share the addresses");
            Check(Of(Rule.Create("Видео",standard+", example.org",Route.Vpn))==null,"no check for a rule with other sites");
            Check(Of(Rule.Create("Видео",standard+", zen.exe",Route.Vpn))==null&&Of(Rule.Create("Видео",standard+", 203.0.113.7",Route.Vpn))==null,"no check for a rule with programs or IP addresses");
            var pinned=Rule.Create("Видео",Settings.YouTube,Route.Vpn);pinned.ServerId=Profile.NodeKey(Links(SampleUri()).Nodes[0]);
            Check(Of(pinned)==null,"no check for a rule with a pinned server");
            // The most exact domain wins, so an exception takes the checked address out of the rule.
            foreach(string host in new[]{"www.youtube.com","i.ytimg.com"})foreach(var mode in new[]{Route.Direct,Route.Dpi})
                Check(Of(vpn,Rule.Create("Исключение",host,mode))==null,$"no check when {host} has its own rule ({mode})");
            Check(Of(vpn,Rule.Create("Студия","studio.youtube.com",Route.Direct))!=null,"an exception for another address does not matter");

            static HttpResponseMessage Jpeg(byte[] data){var a=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(data)};a.Content.Headers.ContentType=new("image/jpeg");return a;}
            byte[] jpeg=[0xFF,0xD8,0xFF,0xE0,..new byte[600]];
            async Task<(bool Good,string Asked)> Video(byte[] picture,int first=204,int last=204)
            {
                int n=0;var net=new Fake(r=>++n==2?Jpeg(picture):Text("",n==1?first:last));bool good;
                try{good=await PingTest.VideoSample(new HttpClient(net),default);}catch(HttpRequestException){good=false;}
                return(good,Row(net.Seen.Select(r=>r.RequestUri!.Host+(r.RequestUri.Host.StartsWith('i')?"":r.RequestUri.AbsolutePath))));
            }
            var ok=await Video(jpeg);
            Check(ok.Good,"204, a JPEG and 204 again pass the YouTube check");
            Same(ok.Asked,"www.youtube.com/generate_204 i.ytimg.com www.youtube.com/generate_204","the preview is asked between two requests to generate_204");
            Check(!(await Video(jpeg,200)).Good&&!(await Video(jpeg,302)).Good&&!(await Video(jpeg,503)).Good,"the first answer must be 204");
            Check(!(await Video(jpeg,204,200)).Good&&!(await Video(jpeg,204,503)).Good,"the second answer must be 204");
            Check(!(await Video([0x89,0x50,0x4E,0x47,..new byte[600]])).Good&&!(await Video(Encoding.UTF8.GetBytes("<html>blocked</html>"))).Good,"a PNG or a page of the provider is no preview");
            Check(!(await Video([])).Good&&!(await Video([0xFF,0xD8])).Good,"an empty or cut answer is no preview");
        }
        static Profile Plan(params Rule[] rules){var p=Settings.Factory().Profile();p.Rules=[..rules];return p;}
        // Stands in for winws2 and the network: answer gives milliseconds, a negative number is a failure after that time.
        sealed class Lab(Func<string,string,bool,int> answer)
        {
            internal readonly List<string> On=[];internal readonly List<(string Strategy,string Formats,double Limit)> Asked=[];
            internal readonly CancellationTokenSource Stop=new();internal int StopAt;
            internal Task<DpiSelection> Run(ServiceTest[] tests,params string[] last)=>DpiSelection.Run(tests,s=>{On.Add(s);return Task.CompletedTask;},(list,limit,_)=>
            {
                Asked.Add((On[^1],string.Join(' ',list.Select(t=>t.Format).Order()),limit.TotalSeconds));if(Asked.Count==StopAt)Stop.Cancel();
                return Task.FromResult(list.Select(t=>answer(On[^1],t.Format,limit.TotalSeconds>2) is var ms&&ms>0?new ProbeResult(t.Name,true,"",ms):new ProbeResult(t.Name,false,"",-ms)).ToArray());
            },(_,_,_,_,_)=>{},Stop.Token,last.Length==0?null:last);
        }
        static async Task StrategyChecks()
        {
            var tests=ServiceProbe.ForProfile(Plan(Rule.Create("YouTube",Settings.YouTube,Route.Dpi),Rule.Create("Discord",Settings.Discord,Route.Dpi)));
            var lab=new Lab((s,_,_)=>s switch{"EXP"=>10,"ALT12"=>20,"GENERAL"=>30,_=>500});var r=await lab.Run(tests);
            Check(lab.On[0]=="ALT7"&&lab.On.Take(24).Distinct().Count()==24,"the first pass tries 24 different strategies, ALT7 first");
            Same(Row(lab.On.Skip(24).Take(3).Order()),"ALT12 EXP GENERAL","the three best are checked again");
            Check(r.Winner.Strategy=="EXP"&&lab.On[^1]=="EXP"&&lab.Asked.Count==27,"the best of three wins and is the one left running");
            Same(Row(r.Preferred),"EXP ALT12 GENERAL","three winners are remembered for the next time, best first");
            Check(lab.Asked.Take(24).All(x=>x.Limit==2)&&lab.Asked.Skip(24).All(x=>x.Limit==4),"two seconds in the first pass, four in the final");
            Same(lab.Asked[0].Formats,"gateway image page redirector stun","the first pass asks Discord API, YouTube page, preview, Google Video and STUN");
            Same(lab.Asked[24].Formats,"204 gateway image page redirector socket stun updates","the final adds the Discord manifest, the WebSocket greeting and 204");
            // Order of the ranking: services, then checks, then time.
            r=await new Lab((s,f,_)=>s=="ALT2"?f is "image" or "stun" or "updates"?-1:1500:s=="ALT3"&&f!="page"?10:-1).Run(tests);
            Same(Row(r.Preferred.Take(2)),"ALT2 ALT3","two working services beat more and faster checks of one");
            Check(r.Winner.Services==2&&r.Confirmations.Single(x=>x.Strategy=="ALT3").Services==1,"YouTube without its page does not count, however many other checks pass");
            r=await new Lab((s,f,_)=>s=="EXP"?f=="image"?-1:1500:s=="ALT4"?f is "image" or "redirector"?-1:10:-1).Run(tests);
            Same(Row(r.Preferred.Take(2)),"EXP ALT4","with equal services more passed checks beat a faster answer");
            r=await new Lab((s,f,_)=>s=="ALT9"?f=="image"?-1900:100:s=="ALT10"?f=="image"?-1:150:s=="ALT11"?f=="image"?-1:f is "page" or "gateway"?1:900:-1).Run(tests);
            Same(Row(r.Preferred),"ALT9 ALT10 ALT11","with equal checks the mean time of successful answers decides, failures do not count");
            Check(r.Winner.Latency==100&&r.Winner.Passed==7,"the time of a failed check is not part of the mean");
            r=await new Lab((s,f,final)=>s switch{"ALT5"=>final&&f=="204"?-1:10,"ALT6"=>final&&f is "image" or "redirector" or "stun" or "updates"?-1:300,_=>-1}).Run(tests);
            Check(r.Trials.MaxBy(x=>x.Services*1000-x.Latency)!.Strategy=="ALT5"&&r.Winner.Strategy=="ALT6","the final decides: YouTube needs the page and 204");
            // YouTube alone.
            var video=ServiceProbe.ForProfile(Plan(Rule.Create("YouTube",Settings.YouTube,Route.Dpi)));
            r=await new Lab((s,f,_)=>s=="ALT2"?f is "image" or "redirector"?5:-1:s=="SIMPLE FAKE ALT2"&&f is "page" or "204"?1900:-1).Run(video);
            Check(r.Winner is {Strategy:"SIMPLE FAKE ALT2",Services:1},"a preview without the page is not a working YouTube");
            r=await new Lab((_,f,_)=>f=="image"?5:-1).Run(video);Check(r.Winner.Services==0&&r.Winner.Passed==1,"previews alone leave no working service");
            r=await new Lab((_,_,_)=>-1).Run(tests);Check(r.Winner.Services==0&&r.Winner.Passed==0,"nothing works: no service is counted, so the program can show an error");
            r=await new Lab((_,f,_)=>f is "gateway" or "socket" or "updates" or "stun"?50:-1).Run(tests);
            Check(r.Winner.Services==1&&r.Winner.Passed==4,"partial success counts one service of two");
            // A known voice node must answer for Discord to count.
            var voice=ServiceProbe.WithVoice(tests,DiscordRtc.Parse(new StringReader(Connect(5)),Clock));string node=voice.Single(t=>t.Address.Contains("rotterdam123")).Format;
            r=await new Lab((s,f,_)=>s=="ALT7"?f==node?-1:10:s=="ALT13"?f is "stun" or "updates" or "image"?-1:900:-1).Run(voice);
            Same(Row(r.Preferred.Take(2)),"ALT13 ALT7","a strategy without an answer of the voice node loses");

            // The next start: three last winners first.
            lab=new Lab((s,f,_)=>s=="ALT5"?700:f=="updates"?-1:10);r=await lab.Run(tests,"EXP","ALT9","ALT5");
            Check(r.Winner.Strategy=="ALT5"&&lab.On.All(x=>x is "EXP" or "ALT9" or "ALT5")&&lab.On[^1]=="ALT5","one of the last winners that passes everything ends the search");
            lab=new Lab((s,f,_)=>s=="ALT14"?20:f=="image"?-1:10);r=await lab.Run(tests,"EXP","ALT9","ALT5");
            Check(Row(lab.On.Take(3))=="EXP ALT9 ALT5"&&lab.On.Distinct().Count()==24&&r.Winner.Strategy=="ALT14","none passes everything: the full pass follows");
            // Cancelling, in the first pass and in the final.
            foreach(int at in new[]{1,5,24,26})
            {
                lab=new Lab((_,_,_)=>10){StopAt=at};bool stopped=false;try{await lab.Run(tests);}catch(OperationCanceledException){stopped=true;}
                Check(stopped&&lab.Asked.Count==at&&lab.On.Count<=at,$"cancelling at check {at} stops the search, no other strategy is started");
            }
        }
        static void ProbeChecks()
        {
            static string Hosts(Profile p,DiscordRtc? rtc=null)=>Row(ServiceProbe.ForProfile(p,rtc).Select(t=>t.Uri.Host).Distinct().Order(StringComparer.Ordinal));
            const string discord="discord.com gateway.discord.gg",updates="updates.discord.com",video="i.ytimg.com redirector.googlevideo.com",stun="stun.l.google.com",page="www.youtube.com";
            Rule You(Route m)=>Rule.Create("YouTube",Settings.YouTube,m);Rule Talk(Route m)=>Rule.Create("Discord",Settings.Discord,m);
            Same(Hosts(Plan(You(Route.Dpi),Talk(Route.Dpi))),$"{discord} {video} {stun} {updates} {page}","both standard rules ask all known addresses");
            Check(ServiceProbe.ForProfile(Plan(Talk(Route.Dpi))).Single(t=>t.Uri.Host==stun).Uri.Port==19302,"STUN is asked at port 19302");
            foreach(var mode in new[]{Route.Vpn,Route.Direct})
            {
                Same(Hosts(Plan(You(Route.Dpi),Talk(mode))),$"{video} {page}",$"Discord {mode}: neither its addresses nor STUN are asked");
                Same(Hosts(Plan(You(mode),Talk(Route.Dpi))),$"{discord} {stun} {updates}",$"YouTube {mode}: its addresses are not asked");
                Same(Hosts(Plan(You(mode),Talk(mode))),"",$"everything {mode}: no requests");
                Same(Hosts(Plan(You(Route.Dpi),Rule.Create("Сайт","www.youtube.com",mode))),video,$"an exact exception {mode} takes the page out");
            }
            Same(Hosts(Plan(Rule.Create("Часть","youtube.com",Route.Dpi))),page,"only the addresses covered by the rule are asked");
            Same(Hosts(Plan(Rule.Create("Часть","ytimg.com",Route.Dpi)))+"|"+Hosts(Plan(Rule.Create("Часть","googlevideo.com",Route.Dpi))),"i.ytimg.com|redirector.googlevideo.com",
                "preview and Google Video have their own domains");
            var p=Plan();p.Default=Route.Dpi;Same(Hosts(p),"","the general mode is no explicit domain rule");
            p=Plan(You(Route.Vpn));p.Default=Route.Dpi;Same(Hosts(p),"","the general mode does not bring back a site sent through VPN");
            Same(Hosts(Plan(Rule.Create("Программа","Discord.exe, zen.exe",Route.Dpi))),"","a rule for programs only asks nothing");
            Same(Hosts(Plan(Rule.Create("Сайт","example.org",Route.Dpi))),"","other sites have no test addresses");
            p=Plan(You(Route.Dpi),Talk(Route.Dpi));p.DpiStrategy="ALT5";Same(Hosts(p),"","a strategy chosen by hand is not checked at start");
            p=Plan(You(Route.Dpi),Talk(Route.Dpi));p.AlternateDpi=true;Same(Hosts(p),"","only ByeDPI: no strategies to check");
            Check(!EnginePlan.Create(p).Native,"only ByeDPI switches zapret off");
            Same(EnginePlan.Create(Plan(Rule.Create("Сайт","example.org",Route.Dpi))).StrategyName??"","ALT7","other sites get ALT7 in the automatic mode");
            // STUN: only with voice processing and never through VPN.
            p=Plan(Talk(Route.Dpi));p.VoiceStun=false;Same(Hosts(p),$"{discord} {updates}","STUN switched off is not asked");
            Same(Hosts(Plan(Rule.Create("Discord",Settings.Discord.Replace("Discord.exe,",""),Route.Dpi))),$"{discord} {updates}","a rule for the site alone has no voice processing and no STUN");
            p=Plan(Talk(Route.Dpi));p.Default=Route.Vpn;Same(Hosts(p),$"{discord} {updates}","STUN that would go through VPN is not asked");
            Same(Hosts(Plan(Talk(Route.Dpi),Rule.Create("Google","google.com",Route.Vpn))),$"{discord} {updates}","neither when a VPN rule covers its address");
            // The voice node comes from the log of the client.
            var known=DiscordRtc.Parse(new StringReader(Connect(5)),Clock);
            Check(ServiceProbe.ForProfile(Plan(Talk(Route.Dpi)),known).Count(t=>t.Uri.Host=="rotterdam123.discord.media"&&t.Uri.Port==2053&&t.Uri.Scheme=="wss")==1,"a known voice node is asked once, at its port");
            Same(Hosts(Plan(Talk(Route.Dpi)),DiscordRtc.Unknown),Hosts(Plan(Talk(Route.Dpi))),"without a node nothing is added");
            Same(Hosts(Plan(You(Route.Dpi),Talk(Route.Vpn)),known),$"{video} {page}","a voice node through VPN is not asked");
            Same(Hosts(Plan(Talk(Route.Dpi),Rule.Create("Голос","rotterdam123.discord.media",Route.Vpn)),known),Hosts(Plan(Talk(Route.Dpi))),"neither with its own VPN rule");
        }
        static readonly DateTime Clock=new(2026,7,10,15,0,0);
        static string Stamp(double minutes)=>$"[{Clock.AddMinutes(-minutes):yyyy-MM-dd HH:mm:ss.fff}] [info]  ";
        static string Connect(double minutes,string address="wss://rotterdam123.discord.media:2053/")=>Stamp(minutes)+"[RTCControlSocket(default)] [CONNECT] "+address+"\n";
        static string State(double minutes,string from,string to)=>Stamp(minutes)+$"[RTCConnection(1123456789012345678, default)] RTC connection state: {from} => {to}\n";
        static void DiscordLog()
        {
            static DiscordRtc Read(params string[] lines)=>DiscordRtc.Parse(new StringReader(string.Concat(lines)),Clock);
            string joined=State(4,"RTC_CONNECTING","RTC_CONNECTED");
            var r=Read(Connect(5),joined);
            Check(r.Connected&&r.State=="RTC_CONNECTED"&&r.Endpoint is {Host:"rotterdam123.discord.media",Port:2053},"RTC_CONNECTED and the node of the client are read");
            Check(!Read(Connect(5)).Connected&&!Read(Connect(5),joined,State(3,"RTC_CONNECTED","RTC_DISCONNECTED")).Connected,"only the last state counts, an attempt to connect is no connection");
            Check(Read(Connect(20),State(9.9,"RTC_CONNECTING","RTC_CONNECTED")).Connected,"a state of the last 10 minutes counts");
            r=Read(Connect(20),State(10.1,"RTC_CONNECTING","RTC_CONNECTED"));Check(!r.Connected&&r.Endpoint!=null,"an older state does not, the node stays known");
            Check(Read(Connect(119.9)).Endpoint!=null&&Read(Connect(120.1)).Endpoint==null,"a node is known for two hours");
            Check(!Read(Connect(-60),State(-60,"RTC_CONNECTING","RTC_CONNECTED")).Connected,"a state from the future is not one of the last 10 minutes");
            Check(Read(Connect(50,"wss://old1.discord.media/"),Connect(5)).Endpoint?.Host=="rotterdam123.discord.media","the last node wins");
            foreach(string bad in new[]{"wss://evil.org:2053/","wss://discord.media.evil.org/","wss://evildiscord.media/","wss://evil.org/rotterdam123.discord.media",
                "wss://rotterdam123.discord.media@evil.org/","wss://203.0.113.7/","wss://127.0.0.1:2053/","ws://rotterdam123.discord.media:2053/","https://rotterdam123.discord.media/"})
            {
                Check(Read(Connect(5,bad)).Endpoint==null,"a foreign address in the log is refused: "+bad);
                Check(!DiscordRtc.Allowed(new(bad+"?v=8")),"a foreign address is not allowed: "+bad);
            }
            Check(DiscordRtc.Allowed(Read(Connect(5)).Endpoint!)&&DiscordRtc.Allowed(new("wss://rotterdam123.discord.media:2053/?v=8")),"a node of discord.media is allowed");
            // Messages and damaged lines may contain the same words.
            string noise=$"{Stamp(1)}[MessageStore] RTC connection state: RTC_CONNECTING => RTC_CONNECTED\n{Stamp(1)}[Chat] look: [CONNECT] wss://evil.discord.media/\nRTC_CONNECTED\n\n[2026-99-99 25:61:00.000] [info]  [RTCConnection(1, default)] RTC connection state: A => RTC_CONNECTED\n[\n"+new string('x',70000)+"\n";
            r=Read(noise);Check(r.State==""&&!r.Connected&&r.Endpoint==null,"other and damaged lines are ignored");
            r=Read(noise,Connect(5),noise,joined,noise);Check(r.Connected&&r.Endpoint?.Host=="rotterdam123.discord.media","they do not hide the real events");
            r=Read(Connect(5,"wss://rotterdam123.discord.media:2053/?v=9&token=SECRET"),joined);
            Check(r.Endpoint!=null&&!r.ToString().Contains("SECRET")&&!r.ToString().Contains("1123456789012345678"),"only time, state and node are kept, no channel and no key");
        }
        // GitHub's answer about a release: name, size, checksum and address of every file.
        static byte[] Github(string tag,params (string Name,long Size,string? Digest,string? Url)[] files)=>Encoding.UTF8.GetBytes(new JsonObject{["tag_name"]=tag,["published_at"]="2026-07-01T10:00:00Z",
            ["assets"]=new JsonArray([..files.Select(f=>new JsonObject{["name"]=f.Name,["size"]=f.Size,["digest"]=f.Digest,
                ["browser_download_url"]=f.Url??$"https://github.com/o/r/releases/download/{tag}/{f.Name}"})])}.ToJsonString());
        static string Sum(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
        static HttpResponseMessage Bytes(byte[] data)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(data)};
        static async Task ReleaseLinks()
        {
            const string api="https://api.github.com/repos/Flowseal/tg-ws-proxy/releases/",web="https://github.com/Flowseal/tg-ws-proxy";
            Same(ReleaseLink.Parse(web).Api+"",api+"latest","a repository means its last release");
            Same(ReleaseLink.Parse(web+"/releases/tag/v1.2.3").Api+"",api+"tags/v1.2.3","a release page means that release");
            Check(ReleaseLink.Parse(web+"/releases/tag/v1").SameRepository(EngineStore.TelegramSource)&&
                !ReleaseLink.Parse("https://github.com/someone/tg-ws-proxy").SameRepository(EngineStore.TelegramSource),"a build of another repository is told apart");
            var file=ReleaseLink.Parse(web+"/releases/download/v1.2.3/TgWsProxy.exe");
            Check(file.Api+""==api+"tags/v1.2.3"&&file.Asset=="TgWsProxy.exe","a file link means that file of that release");
            foreach(string bad in new[]{"https://gitlab.com/a/b","https://github.com.evil.org/a/b","https://evilgithub.com/a/b","https://github.com@evil.org/a/b","https://evil.org/github.com/a/b",
                "http://github.com/a/b","https://github.com/a","https://evil.org/?u=https://github.com/a/b","file:///C:/a/b",""})
                Throws(()=>ReleaseLink.Parse(bad),"a link to another site is refused: "+bad);
            string sha=new('a',64);var link=ReleaseLink.Parse("https://github.com/o/r");
            var net=new Fake(_=>Text(Encoding.UTF8.GetString(Github("2.1.0",("good.zip",5,"sha256:"+sha,null),("none.zip",5,null,null),("md5.zip",5,"md5:"+new string('a',32),null),
                ("short.zip",5,"sha256:"+sha[1..],null),("far.zip",5,"sha256:"+sha,"https://evil.org/far.zip")))));
            var found=await Releases.Find(link,default,net);
            Same(Row(found.Assets.Select(a=>a.Name)),"good.zip","files without a SHA-256 of GitHub or from another site are not offered");
            Check(found.Tag=="2.1.0"&&found.Published==new DateTimeOffset(2026,7,1,10,0,0,TimeSpan.Zero)&&found.Assets[0].Size==5,"version, size and date are shown");
            Same(Row(net.Seen.Select(r=>r.RequestUri)),"https://api.github.com/repos/o/r/releases/latest","checking for a version downloads nothing");
            await Refused(async()=>EngineStore.PickZapret(await Releases.Find(link,default,new Fake(_=>Text(Encoding.UTF8.GetString(Github("2.1.0",("none.zip",5,null,null))))))),"a release without checksums is refused");
            await Refused(async()=>EngineStore.PickZapret(await Releases.Find(ReleaseLink.Parse("https://github.com/o/r/releases/download/2.1.0/none.zip"),default,net)),
                "a file without a checksum is not replaced by its neighbour");
            net=new Fake(r=>r.RequestUri!.Host=="api.github.com"?new(HttpStatusCode.Found){Headers={Location=new("https://evil.org/api")}}:Text("{}"));bool failed=false;
            try{await Releases.Find(link,default,net);}catch(Exception e) when(e is InvalidDataException or HttpRequestException){failed=true;}
            Check(failed&&net.Seen.All(r=>r.RequestUri!.Host!="evil.org"),"an answer that leads to another site is refused");
        }
        // The connection breaks after the first bytes.
        sealed class Cut(byte[] part):HttpContent
        {
            protected override async Task SerializeToStreamAsync(Stream s,TransportContext? c){await s.WriteAsync(part);throw new IOException("cut");}
            protected override bool TryComputeLength(out long n){n=0;return false;}
        }
        static void DownloadChecks()
        {
            byte[] data=RandomNumberGenerator.GetBytes(200000),other=[..data],before=[1,2,3],less=data[..^1],more=[..data,0];other[^1]^=1;
            const string address="https://github.com/o/r/releases/download/1/tool.exe",store="https://release-assets.githubusercontent.com/tool",evil="https://evil.org/tool.exe";
            static HttpResponseMessage To(string url)=>new(HttpStatusCode.Found){Headers={Location=new(url)}};
            void Get(string label,Func<HttpRequestMessage,HttpResponseMessage> answer,bool good=false,byte[]? sum=null,long limit=1<<20,string url=address,CancellationTokenSource? stop=null)=>Folder(path=>
            {
                string target=Path.Combine(path,"tool.exe");File.WriteAllBytes(target,before);var net=new Fake(answer);bool failed=false;
                try{Wait(Releases.Download(new("tool.exe",data.Length,Sum(sum??data),new(url)),target,limit,null,stop?.Token??default,net));
                    }catch(Exception e) when(e is not(NullReferenceException or ArgumentException)){failed=true;}
                Check(failed!=good&&File.ReadAllBytes(target).SequenceEqual(good?data:before),good?label:label+": refused, the old file stays");
                Same(Row(Directory.GetFileSystemEntries(path).Select(Path.GetFileName)),"tool.exe",label+": no temporary files stay");
                Check(net.Seen.All(r=>r.RequestUri!.Host!="evil.org"&&r.RequestUri.Scheme=="https"),label+": only GitHub is asked, only over HTTPS");
            });
            Get("a matching file replaces the old one",_=>Bytes(data),true);Get("wrong SHA-256",_=>Bytes(other));
            Get("one byte less than GitHub says",_=>Bytes(less),sum:less);Get("one byte more than GitHub says",_=>Bytes(more),sum:more);
            Get("larger than allowed",_=>Bytes(data),limit:data.Length-1);Get("HTTP 404",_=>Text("no",404));
            Get("broken connection",_=>new(HttpStatusCode.OK){Content=new Cut(data[..90000])});
            var stop=new CancellationTokenSource();Get("cancelled",_=>{stop.Cancel();return Bytes(data);},stop:stop);
            Get("a redirect inside GitHub is followed",r=>r.RequestUri!.Host=="github.com"?To(store):Bytes(data),true);
            Get("redirect to another site",r=>r.RequestUri!.Host=="github.com"?To(evil):Bytes(data));
            Get("second redirect to another site",r=>r.RequestUri!.Host switch{"github.com"=>To(store),"evil.org"=>Bytes(data),_=>To(evil)});
            Get("redirect without encryption",r=>r.RequestUri!.Scheme=="https"?To("http://github.com/o/r/tool.exe"):Bytes(data));Get("a file of another site",_=>Bytes(data),url:evil);
            int hops=0;Get("endless redirects",_=>++hops>200?throw new TimeoutException():To(address));Check(hops is >0 and <=200,"endless redirects end by themselves");
        }
        static byte[] Zip(IEnumerable<(string Name,string Body)> files)
        {
            var all=new MemoryStream();
            using(var zip=new ZipArchive(all,ZipArchiveMode.Create,true))foreach(var(name,body) in files){using var o=zip.CreateEntry(name).Open();o.Write(Encoding.UTF8.GetBytes(body));}
            return all.ToArray();
        }
        static void EngineChecks()
        {
            // A release for zapret2 with three strategies: the real list of files with other contents, profiles as in general*.bat.
            string root=Path.Combine(AppContext.BaseDirectory,"engine","zapret");
            static string Bat(string name)=>"@echo off\r\nstart \"zapret\" /min \"%~dp0bin\\winws2.exe\" "+string.Join(" ^\r\n",Strategies.Original(name).Select(x=>x.Contains(' ')?x.Replace("=","=\"")+"\"":x))+"\r\n";
            (string Name,string Body)[] files=[..Directory.GetFiles(root,"*",SearchOption.AllDirectories).Select(f=>(Path.GetRelativePath(root,f).Replace('\\','/'),"body of "+Path.GetFileName(f))),
                ("general.bat",Bat("GENERAL")),("general (ALT7).bat",Bat("ALT7")),("general (ALT2).bat",Bat("ALT2")),("service.bat","calc.exe")];
            byte[] good=Zip(files),old=Zip(files.Select(f=>(f.Name.Replace("winws2","winws"),f.Body)));
            static Task<ZapretPackage?> Fetch(EngineStore store,byte[] zip,byte[] sent)=>store.FetchZapret(new("zapret.zip",zip.Length,Sum(zip),
                new("https://github.com/o/r/releases/download/2.1.0/zapret.zip")),null,default,new Fake(_=>Bytes(sent)));
            EngineStore Installed(string path){var store=new EngineStore(path);store.UseZapret(new(ReleaseLink.Parse("https://github.com/o/r"),"2.1.0",DateTimeOffset.UnixEpoch,[]),
                Fetch(store,good,good).GetAwaiter().GetResult());store.Save();return store;}
            void Broken(string label,Action<string> damage)=>Folder(path=>
            {
                Installed(path);damage(path);string? said=new EngineStore(path).UseInstalledZapret();
                Check(!string.IsNullOrWhiteSpace(said)&&Zapret.Package==null&&Strategies.Names.Length==24,label+": back to the built-in version with a message");
            });
            static string[] Disk(string path)=>[..Directory.GetFiles(path,"*",SearchOption.AllDirectories).Select(f=>Path.GetFileName(f)!)];
            static string One(string path,string name)=>Directory.GetFiles(path,name,SearchOption.AllDirectories).Single();
            try
            {
                Folder(path=>
                {
                    var store=new EngineStore(path);
                    Wait(Refused(()=>Fetch(store,old,old),"a build without winws2, older than 2.0.0, is refused"));
                    Wait(Refused(()=>Fetch(store,good,[..good[..^1],7]),"an archive with another SHA-256 is refused"));
                    Same(Row(Disk(path).Where(f=>f!="engines.json")),"","nothing of a refused build stays on disk");
                    Check(Zapret.Package==null&&store.Settings.Zapret.Tag=="","a refused build is not in use");
                    store=Installed(path);Same(Row(Strategies.Names.Order(StringComparer.Ordinal)),"ALT2 ALT7 GENERAL","the strategies come from the profiles of the new version");
                    Check(Disk(path).Contains("winws2.exe")&&Disk(path).All(f=>!f.EndsWith(".bat")),"the .bat files are read as text and never unpacked");
                    // Strategies that are gone return to the automatic choice, others stay.
                    var s=Settings.Factory();s.DpiStrategy="ALT2";s.Rules[0].Strategy="EXP";s.Rules[1].Strategy="ALT7";
                    Check(s.ForgetMissingStrategies()&&s.Rules[0].Strategy==Strategies.Auto&&s.Rules[1].Strategy=="ALT7"&&s.DpiStrategy=="ALT2","only missing strategies of rules become automatic");
                    s.DpiStrategy="ALT14";Check(s.ForgetMissingStrategies()&&s.DpiStrategy==Strategies.Auto&&!s.ForgetMissingStrategies(),"so does a missing general strategy, once");
                    store.ResetZapret();Check(Zapret.Package==null&&Strategies.Names.Length==24&&store.Settings.Zapret.Tag=="","the built-in version comes back on request");
                });
                Folder(path=>
                {
                    Installed(path);Zapret.Use(null);var again=new EngineStore(path);
                    Check(again.UseInstalledZapret()==null&&Zapret.Package!=null&&again.Settings.Zapret.Tag=="2.1.0"&&Strategies.Names.Length==3,"the next start uses the downloaded version without a message");
                });
                Broken("a changed file",path=>File.AppendAllText(One(path,"WinDivert.dll"),"x"));Broken("a file removed by an antivirus",path=>File.Delete(One(path,"winws2.exe")));
                Broken("everything removed",path=>{foreach(string d in Directory.GetDirectories(path))Directory.Delete(d,true);});
            }
            finally{Zapret.Use(null);Strategies.Use(null);}
        }
        static void TelegramChecks()
        {
            Folder(path=>
            {
                using var proxy=new TelegramProxy(path);var first=proxy.Prepare();
                Check(first.Host=="127.0.0.1"&&first.Port is >0 and <65536&&first.Secret.Length==32&&first.Secret.All(Uri.IsHexDigit),"the proxy listens on this computer only, with a random secret");
                Same(first.Link,$"tg://proxy?server=127.0.0.1&port={first.Port}&secret=dd{first.Secret}","the link for Telegram Desktop");
                Check(proxy.Prepare()==first&&new TelegramProxy(path).Read()==first,"the secret stays, so Telegram needs no new link after a restart");
                string file=Directory.GetFiles(path,"config.json",SearchOption.AllDirectories).Single();
                var set=JsonNode.Parse(File.ReadAllText(file))!.AsObject();Check(set["check_updates"]?.GetValue<bool>()==false,"the program does not update itself, Moonlithe does");
                // The user changes settings in the program itself, through its tray icon.
                string mine=new('b',32);set["port"]=24431;set["secret"]=mine;set["verbose"]=true;File.WriteAllText(file,set.ToJsonString());
                var kept=proxy.Prepare();
                Check(kept.Port==24431&&kept.Secret==mine&&JsonNode.Parse(File.ReadAllText(file))!["verbose"]?.GetValue<bool>()==true,"settings made in the program are kept");
            });
            Folder(path=>{using var one=new TelegramProxy(Directory.CreateDirectory(Path.Combine(path,"1")).FullName);using var two=new TelegramProxy(Directory.CreateDirectory(Path.Combine(path,
                "2")).FullName);Check(one.Prepare().Secret!=two.Prepare().Secret,"every installation has its own secret");});
            Folder(path=>
            {
                byte[] v1=[..Encoding.ASCII.GetBytes("MZ"),..RandomNumberGenerator.GetBytes(5000)],v2=[..v1,1,2,3];var store=new EngineStore(path);
                string program=TelegramProxy.Program(store.TelegramFolder);int stops=0;
                Task Fetch(byte[] wanted,byte[] sent,string tag){var asset=new ReleaseAsset("TgWsProxy_windows.exe",wanted.Length,Sum(wanted),
                    new("https://github.com/o/r/releases/download/1/TgWsProxy_windows.exe"));return store.FetchTelegram(new(ReleaseLink.Parse("https://github.com/o/r"),tag,DateTimeOffset.UnixEpoch,
                    [asset]),asset,()=>{stops++;return Task.CompletedTask;},null,default,new Fake(_=>Bytes(sent)));}
                Wait(Refused(()=>Fetch(v1,v2,"1.0"),"a damaged first download is refused"));Check(!File.Exists(program)&&store.Settings.Telegram.Tag=="","and no program appears");
                Wait(Fetch(v1,v1,"1.0"));
                Check(File.ReadAllBytes(program).SequenceEqual(v1)&&new EngineStore(path).Settings.Telegram is {Tag:"1.0"} t&&t.Sha==Sum(v1),"a matching download is installed and remembered");
                Wait(Refused(()=>Fetch(v2,v1,"1.1"),"a damaged update is refused"));
                Check(File.ReadAllBytes(program).SequenceEqual(v1)&&store.Settings.Telegram.Tag=="1.0","and the old program stays");
                Wait(Fetch(v2,v2,"1.1"));Check(File.ReadAllBytes(program).SequenceEqual(v2)&&store.Settings.Telegram.Tag=="1.1"&&stops>0,"an update stops the program and replaces it");
                Same(Row(Directory.GetFiles(store.TelegramFolder,"*.*").Select(Path.GetFileName).Where(f=>f!.Contains("TgWs"))),"TgWsProxy.exe","no temporary files stay");
                // The file was changed after the download, for example by its own updater. It is no program, so nothing could start even if this went wrong.
                File.AppendAllText(program,"x");using var proxy=new TelegramProxy(store.TelegramFolder);
                if(!proxy.External){Wait(Refused(()=>proxy.Start(store.Settings.Telegram.Sha,default),"a changed program file is not started"));Check(!proxy.Running,"and nothing runs");}
            });
        }
        static void ServerChecks()
        {
            // By flag, name or city, the flag first. The second row: one name inside another.
            foreach(var(name,code) in new[]{("🇸🇪 Fast","SE"),("Швеция 2","SE"),("Sweden #1","SE"),("Стокгольм","SE"),("stockholm-3","SE"),("Frankfurt","DE"),("Амстердам","NL"),("London 1","GB"),
                ("Токио","JP"),("New York","US"),("Paris","FR"),("Варшава","PL"),("Хельсинки","FI"),("🇩🇪 Москва","DE"),("Стамбул","TR"),("США","US"),("ОАЭ","AE"),("Чехия","CZ"),
                ("Romania","RO"),("Nigeria","NG"),("Нигерия","NG"),("Индонезия","ID"),("Новая Зеландия","NZ"),("Южная Корея","KR"),
                    ("Belarus","BY"),("Австрия","AT"),("Австралия","AU"),("Словения","SI"),("Словакия","SK")})
                Same(Countries.Of(name).Code,code,$"the country {code} is recognised in {(char.IsAscii(name[0])?name:"its name")}");
            foreach(string name in new[]{"Server 1","Быстрый","VLESS Reality","Premium","1"})Check(Countries.Of(name)==Countries.Unknown,"no country is invented for a name without one");
            Same(Countries.Get("SE").Name+", "+Countries.Get("DE").Name+", "+Countries.Get("JP").Name,"Швеция, Германия, Япония","countries are named in Russian");
            Same(Row(new PingReport(DateTimeOffset.UtcNow,false,[90,null,15,300,null,20]).Order()),"2 5 0 3 1 4","servers are listed by ping, those without an answer last");
            var s=Links(SampleUri("Швеция 1","a.example.org"),SampleUri("🇸🇪 Fast","b.example.org"),SampleUri("Париж","c.example.org"));int?[] ms=[80,35,null];
            var places=SubscriptionWindow.Places(s,i=>ms[i],i=>false);
            Check(places["SE"].Ms==35&&places["FR"].Ms==null&&places.Count==2,"a country shows the ping of its fastest server");
            var tile=new PlaceTile(null,false);tile.Show("Швеция","",42,false);string time=tile.Time;tile.Show("Швеция","",null,false);string silent=tile.Time;
            tile.Show("Швеция","",null,true);
            Check(time.Contains("42")&&silent!=""&&!silent.Any(char.IsDigit)&&tile.Time!=silent,"a server shows its ping, no answer is said in words, a running test is not a failure");
            Check(Measured(s,"",null,80,35,null).Choice is var choice&&choice.Contains("Fast")&&choice.Contains("35"),"the automatic choice names its server and ping");
        }
    }
}
