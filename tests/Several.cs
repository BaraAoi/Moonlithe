using Moonlithe;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

internal static partial class Tests
{
    // A second provider with countries that partly repeat those of DemoWorld.
    static Subscription DemoWork()
    {
        string[] names=["🇳🇱 Office 1","🇳🇱 Office 2","🇪🇸 Мадрид","🇮🇹 Милан","🇩🇪 Мюнхен"];
        var lines=string.Join('\n',names.Select((n,i)=>SampleUri(n,$"w{i}.example.net")));
        return SubscriptionParser.Parse(lines,new(){["profile-title"]="Рабочая",["subscription-userinfo"]="download=1073741824; expire=1940000000"})
            with {Active=true,Refresh=true,Automatic=true,Source="https://work.example.net/list",Updated=DateTimeOffset.Parse("2026-03-14T09:30:00Z")};
    }
    static Subscription Two(Subscription? home=null,Subscription? work=null)
    {
        var both=(home??DemoWorld()).Add(work??DemoWork());
        int?[] ms=[..both.Ping!.Ms[..24],35,49,95,88,null];
        return both.WithPing(new(DateTimeOffset.Now,false,ms));
    }

    static void SeveralSubscriptions()
    {
        var home=DemoWorld();var work=DemoWork();
        var both=home.Add(work);both.Validate();
        Check(both.Nodes.Count==29 && both.Parts!.Select(p=>p.Count).SequenceEqual(new[]{24,5}) && both.Title=="2 подписки" && both.Origins[1].Source==work.Source && both.Source==null,
            "a second subscription stands next to the first one");
        Check(both.Selected==home.Selected && both.Automatic && both.Ping!.Recheck && both.Ping.Ms[..24].SequenceEqual(home.Ping!.Ms) && both.Ping.Ms[24..].All(x=>x==null),
            "adding keeps the choice and the known ping");
        both=Two(home,work);
        Check(both.Best==24 && both.Index==24 && both.Choose()==work.Nodes[0],"the automatic choice compares servers of all subscriptions");
        var inside=(both with {Only=0}).WithPing(both.Ping!);
        Check(inside.Selected.Caption=="Москва" && (both with {Only=0,Area="NL"}).Best==3 && (both with {Area="NL"}).Best==24,"the automatic choice inside one subscription");
        Throws(()=>(both with {Only=0,Area="ES"}).Validate(),"a country that the chosen subscription does not have");
        Throws(()=>(both with {Only=2}).Validate(),"an unknown subscription");
        Throws(()=>(both with {Nodes=both.Nodes[..28],Ping=null}).Validate(),"lists that do not match the servers");

        Check(home.Add(home).Add(home).Parts!.Select(p=>p.Title).SequenceEqual(new[]{"Моя подписка","Моя подписка 2","Моя подписка 3"}),"names do not repeat");
        var third=both.Add(Demo());third.Validate();
        var manual=third with {Automatic=false,Index=26};
        Check(manual.Take(1) is {Automatic:false,Index:2,Parts:null,Title:"Рабочая"} one && one.Nodes.SequenceEqual(work.Nodes) && one.Ping!.Ms.SequenceEqual(new int?[]{35,49,95,88,null}) &&
            manual.Take(0) is {Automatic:true,Index:0},"one of the lists as a subscription of its own");
        var less=manual.Drop(0)!;less.Validate();
        Check(!less.Automatic && less.Index==2 && less.Selected==work.Nodes[2] && less.Parts!.Count==2 && less.Ping!.Ms[..5].SequenceEqual(new int?[]{35,49,95,88,null}),"removal keeps the chosen server");
        var last=less.Drop(1)!;last.Validate();
        Check(last.Parts==null && last.Only==null && last.Title=="Рабочая" && last.Source==work.Source && last.Refresh && last.Selected==work.Nodes[2] && last.Drop(0)==null,"the last one is an ordinary subscription");
        Check(manual.Drop(1)! is {Automatic:true} back && back.Best==back.Index && back.Selected.Caption=="Москва","removal of the chosen server returns the automatic choice");
        Check((third with {Only=2}).Drop(0)!.Only==1 && (third with {Only=0}).Drop(0)!.Only==null && (third with {Area="ES"}).Drop(1)!.Area=="","the limits of the automatic choice follow the removal");

        // An update of one list: the same servers in another order with new keys, one more in front.
        var fresh=SubscriptionParser.Parse(string.Join('\n',new[]{(4,"🇩🇪 Мюнхен"),(2,"🇪🇸 Мадрид"),(9,"🇵🇹 Порту"),(0,"🇳🇱 Office 1")}.Select(x=>SampleUri(x.Item2,$"w{x.Item1}.example.net"))));
        var updated=manual.Put(1,fresh.PreserveSelection(manual.Take(1)));updated.Validate();
        Check(updated.Parts!.Select(p=>p.Count).SequenceEqual(new[]{24,4,8}) && !updated.Automatic && updated.Index==25 && updated.Selected.Caption=="Мадрид" && updated.Ping!.Recheck &&
            updated.Ping.Ms[24..28].SequenceEqual(new int?[]{null,95,null,35}) && updated.Ping.Ms[..24].SequenceEqual(both.Ping!.Ms[..24]),"an update of one list keeps the choice and the others");
        Throws(()=>manual.Put(1,(fresh with {Nodes=fresh.Nodes[2..]}).PreserveSelection(manual.Take(1))),"an update without the chosen server is refused");
        var other=manual.Put(1,home,true);other.Validate();
        Check(other.Automatic && other.Parts![1].Title=="Моя подписка 2" && other.Nodes.Count==56 && (manual with {Index=3}).Put(1,home,true) is {Automatic:false,Index:3},"another link in the place of one subscription");

        var over=both with {Parts=[both.Parts![0],both.Parts[1] with {Expires=DateTimeOffset.UtcNow.AddDays(-1)}]};
        over.Validate();over.EnsureCurrent();
        Check(over.Best==13 && over.WithPing(over.Ping!).Choose().Caption=="Москва","servers of an expired subscription are left out");
        Throws(()=>(over with {Automatic=false,Index=24}).EnsureCurrent(),"a server of an expired subscription is refused");
        Throws(()=>(over with {Only=1}).EnsureCurrent(),"an expired subscription alone is refused");
        (over with {Area="ES"}).Validate();
        var plan=new Profile{Rules=[new(){Name="Работа",Mode=Route.Vpn,Domains=["example.org"],ServerId=Profile.NodeKey(work.Nodes[1])}]};
        both.EnsureCurrent(plan);
        Throws(()=>over.EnsureCurrent(plan),"a rule with a server of an expired subscription");

        // The same server from two providers is one server for the rules. Two alike in one list are not.
        var twin=SubscriptionParser.Parse(SampleUri("🇳🇱 Office 1","w0.example.net")+"\n"+SampleUri("🇫🇷 Лион","x.example.net"));
        var mixed=both.Add(twin with {Source="https://third.example.net/list"});
        plan.Rules[0].ServerId=Profile.NodeKey(work.Nodes[0]);
        plan.ResolvePins(mixed.Named().Select(x=>x.Node));
        Check(mixed.Named().Count()==30 && plan.Pins.Single().Value==work.Nodes[0],"the same server in two subscriptions");
        var alike=twin with {Nodes=[twin.Nodes[0],SubscriptionParser.Parse(SampleUri("🇳🇱 Office 1","w0.example.net")).Nodes[0],twin.Nodes[1]]};
        Throws(()=>plan.ResolvePins(both.Add(alike).Named().Select(x=>x.Node)),"two alike servers in one list stay ambiguous");

        var big=home with {Nodes=Enumerable.Range(0,256).Select(i=>home.Nodes[i%24]).ToList(),Ping=null};
        var many=big.Add(big).Add(big).Add(big);many.Validate();
        Throws(()=>many.Add(work).Validate(),"up to 1024 servers together");

        var path=Path.Combine(Directory.CreateDirectory(".cache/tests").FullName,Guid.NewGuid().ToString("N"));
        var store=new SubscriptionStore(path);
        try
        {
            store.Save(manual);
            var read=store.Load()!;
            Check(read.Parts!.Count==3 && read.Parts[1].Title=="Рабочая" && read.Parts[1].Expires==work.Expires && !read.Automatic && read.Index==26 && read.Ping!.Ms.SequenceEqual(manual.Ping!.Ms) &&
                read.Selected.Uuid==manual.Selected.Uuid && read.Parts[2].Interval==12,"several subscriptions survive a restart");
            store.Save(many);Check(store.Load()!.Nodes.Count==1024,"1024 servers on disk");
            string single=JsonSerializer.Serialize(home);
            Check(!single.Contains("\"Parts\"") && !single.Contains("\"Only\"") && JsonSerializer.Deserialize<Subscription>(single)! is {Parts:null,Title:"Моя подписка",Nodes.Count:24},"one subscription is saved as before");
        }
        finally{File.Delete(store.FileName);if(Directory.Exists(path))Directory.Delete(path);}
    }

    // The engine has to hold all lists together while their ping is measured. Nothing is sent.
    static async Task ManyServers()
    {
        var nodes=Enumerable.Range(0,1024).Select(i=>SubscriptionParser.Parse(i%4==0?Tls("Сервер "+i).Replace("two.",$"t{i}."):SampleUri("Сервер "+i,$"m{i}.example.org")).Nodes[0]).ToList();
        var timer=Stopwatch.StartNew();
        var test=new PingTest(Engines.FreePort());
        using var core=await Engines.StartCore(nodes,relay=>test.Configuration(nodes,relay:relay));
        // Only the greeting of SOCKS, so nothing leaves this computer: every server has its own name on the test port.
        var config=JsonDocument.Parse(test.Configuration(nodes)).RootElement.GetProperty("inbounds")[0];
        var users=config.GetProperty("users").EnumerateArray().Select(u=>(Name:u.GetProperty("username").GetString()!,Password:u.GetProperty("password").GetString()!)).ToArray();
        async Task<bool> Greeted(string name,string password)
        {
            using var socket=new System.Net.Sockets.TcpClient();await socket.ConnectAsync(System.Net.IPAddress.Loopback,config.GetProperty("listen_port").GetInt32());
            var stream=socket.GetStream();byte[] answer=new byte[2],a=System.Text.Encoding.ASCII.GetBytes(name),b=System.Text.Encoding.ASCII.GetBytes(password);
            await stream.WriteAsync(new byte[]{5,1,2});await stream.ReadExactlyAsync(answer);
            if(answer[1]!=2)return false;
            await stream.WriteAsync((byte[])[1,(byte)a.Length,..a,(byte)b.Length,..b]);
            return await stream.ReadAtLeastAsync(answer,2,false)==2 && answer[1]==0;
        }
        bool all=users.Length==1024 && users.Select(u=>u.Name).Distinct().Count()==1024;
        foreach(int i in new[]{0,1,255,256,511,1023})all&=await Greeted(users[i].Name,users[i].Password);
        Check(all && !await Greeted(users[0].Name,"wrong") && !await Greeted("probe-1024",users[0].Password) && !core.Exited,
            $"1024 servers are ready for the ping test in {timer.ElapsedMilliseconds} ms, {core.Process.WorkingSet64/1048576} MB, and only for this test");
    }

    static void SeveralRender(Action<string,int,int> snap,Action<FrameworkElement> use,Action<FrameworkElement?> press)
    {
        var w=new SubscriptionWindow(null,Two(),true);
        use((FrameworkElement)w.Content);
        PlaceTile Of(GlideList list,string key)=>(PlaceTile)list.Item(key)!;
        snap("several-all",978,788);
        Check(w.Tabs.Keys.SequenceEqual(new[]{"-1","0","1"}) && w.Tabs.Selected=="-1" && w.TitleText.Text=="2 подписки" && Of(w.Tabs,"0").Title=="Моя подписка" && Of(w.Tabs,"1").Time=="35 мс","a tile for every subscription");
        Check(w.PlaceText.Text=="Нидерланды" && w.Selection.Text.Contains("Office 1") && Of(w.CountryList,"NL").Note=="5 серверов" && w.ServerList.Keys.Count==30 && Of(w.ServerList,"24").Note.StartsWith("Рабочая"),"all servers together");
        Check(w.Replace.Visibility!=Visibility.Visible && w.Remove.Visibility!=Visibility.Visible && w.More.Visibility==Visibility.Visible && w.Update.Visibility==Visibility.Visible,"replacing and removing need one subscription");
        press(w.Tabs.Item("1"));
        snap("several-one",978,788);
        Check(w.TitleText.Text=="Рабочая" && w.CountryList.Selected==null && w.CountryList.Keys.SequenceEqual(new[]{"","NL","IT","ES","DE"}) && w.ServerList.Keys.Count==6 && w.PlaceText.Text=="Нидерланды" &&
            w.Replace.Visibility==Visibility.Visible && w.Remove.Visibility==Visibility.Visible,"a look into one subscription does not change the choice");
        press(w.CountryList.Item("ES"));
        Check(w.PlaceText.Text=="Испания" && w.CountryList.Selected=="ES" && w.Result.Text.Contains("«Рабочая»"),"a country inside one subscription");
        press(w.Tabs.Item("0"));
        Check(w.CountryList.Selected==null && w.PlaceText.Text=="Испания","the choice stays in the other subscription");
        press(w.CountryList.Item(""));
        Check(w.PlaceText.Text=="Россия" && w.BigTime.Text=="38 мс","the fastest server of one subscription");
        press(w.Replace);
        Check(w.ImportPanel.Visibility==Visibility.Visible && w.InputHint.Text.Contains("«Моя подписка»") && w.ImportButton.Content.ToString()=="Заменить","a new link for one subscription");
        press(w.More);
        Check(w.ImportButton.Content.ToString()=="Добавить" && w.Replace.Content.ToString()=="Заменить","one more subscription");
        snap("several-add",978,788);
        snap("several-small",818,618);
        press(w.More);press(w.Remove);
        snap("several-left",978,788);
        Check(w.Tabs.Keys.Count==0 && w.TabScroll.Visibility!=Visibility.Visible && w.TitleText.Text=="Рабочая" && w.PlaceText.Text=="Нидерланды" && w.CountryList.Selected=="" && w.Replace.Visibility==Visibility.Visible,"the last subscription without tiles");
        w.Close();
        var full=Two().Add(Demo() with {Title="Запасная, оплачена до конца года",Expires=DateTimeOffset.UtcNow.AddDays(-3)}).Add(DemoWork() with {Title="Телефон"}).Add(DemoWork() with {Title="Друг"});
        w=new SubscriptionWindow(null,full with {Only=1},true);
        use((FrameworkElement)w.Content);
        Check(w.Tabs.Selected=="1" && w.Tabs.Keys.Count==6,"the window opens with the chosen subscription");
        press(w.Tabs.Item("-1"));
        snap("several-five",978,788);
        Check(w.Usage.Text.StartsWith("Истекла подписка"),"the expired one is named");
        w.Close();
    }
}
