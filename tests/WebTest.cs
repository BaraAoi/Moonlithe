using Moonlithe;
using System.IO;

internal static partial class Tests
{
    static async Task WebTest(bool vpn,bool isolate)
    {
        using var limit=new CancellationTokenSource(45000);
        int port=vpn?Engines.FreePort():0;
        ManagedChild? proxy=null;
        try
        {
            if(vpn)
            {
                var s=new SubscriptionStore().Load();
                if(s?.Active!=true)throw new InvalidOperationException("No selected subscription");
                s.EnsureCurrent();
                var profile=new Profile{Default=Route.Direct,Vless=s.Selected,Rules=MainWindow.BrowserRules()};
                proxy=await Engines.StartCore(isolate?EdgeSites.Config(s.Selected,port):Routing.Build(profile,0,port,new Switchboard()));
                await Task.Delay(300,limit.Token);
            }
            var results=await SiteCheck.Run(port,limit.Token,isolate);
            Console.WriteLine(vpn?"Selected VPN for site templates only":"Current rules");
            foreach(var r in results)Console.WriteLine(r);
            Check(results.All(r=>r.Success || r.Name=="Яндекс" && r.Detail.Contains("Я не робот")),"HTTPS connectivity, challenge reported separately");
        }
        finally{proxy?.Dispose();}
    }
}
