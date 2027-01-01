using Moonlithe;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Button=System.Windows.Controls.Button;
using System.Windows.Media.Imaging;

internal static partial class Tests
{
    // A real subscription: the link comes from the environment, so that it is not left in the command history.
    // Prints names, protocols and pings only.
    static async Task LiveSubscription()
    {
        Console.OutputEncoding=Encoding.UTF8;
        string link=Environment.GetEnvironmentVariable("MOONLITHE_SUBSCRIPTION")??throw new InvalidOperationException("Set MOONLITHE_SUBSCRIPTION");
        var fetched=await SubscriptionClient.Fetch(SubscriptionParser.Clean(link),false,default);
        var timer=Stopwatch.StartNew();
        var sub=await SubscriptionClient.CheckEngine(fetched);
        Console.WriteLine($"{sub.Title}: {sub.Nodes.Count} servers, {sub.Skipped} skipped, engines checked in {timer.ElapsedMilliseconds} ms. {sub.Usage}");
        Check(sub.Nodes.Count>0 && sub.Nodes.Count==fetched.Nodes.Count,"engines accept every parsed server");
        var again=(await SubscriptionClient.Fetch(SubscriptionParser.Clean(link),false,default)).PreserveSelection(sub);
        int moved=again.Nodes.Zip(sub.Nodes).Count(x=>x.First.Host!=x.Second.Host);
        Check(again.Nodes.Select(Profile.NodeKey).SequenceEqual(sub.Nodes.Select(Profile.NodeKey)),$"server keys survive an update, {moved} addresses changed");
        timer.Restart();
        var report=await PingTest.Run(sub,null,default);
        Console.WriteLine($"Ping of all servers: {timer.ElapsedMilliseconds} ms");
        foreach(var group in sub.Nodes.Select((n,i)=>(n,i)).GroupBy(x=>Countries.Of(x.n)).OrderBy(g=>g.Key.Name))
        {
            Console.WriteLine($"  {group.Key.Name} ({group.Key.Code})");
            foreach(var (n,i) in group)Console.WriteLine($"    {(report.Ms[i]?.ToString()??"-"),5}  {n.Caption}  |  {n.Protocol} {n.Transport} {n.Security}{(n.NeedsRelay?" Xray":"")}{(n.Weak?" weak":"")}");
        }
        Check(report.Best!=null,"servers answer through the engines");
        if(sub.Nodes.Any(n=>n.NeedsRelay))Check(sub.Nodes.Select((n,i)=>(n,i)).Any(x=>x.n.NeedsRelay && report.Ms[x.i]>0),"a server that needs Xray answers");
        // The ping and the full check must agree: the check builds the same routing as a real connection.
        var top=sub.Ranked(report).Take(9).ToArray();using var few=new SemaphoreSlim(3);
        var checks=await Task.WhenAll(top.Select(async i=>{
            await few.WaitAsync();
            try{var timer=Stopwatch.StartNew();return (i,await NodeCheck.Run(sub.Nodes[i],default),timer.ElapsedMilliseconds);}finally{few.Release();}}));
        foreach(var (i,result,time) in checks)Console.WriteLine($"  {report.Ms[i],4} ms  {sub.Nodes[i].Caption}: {result.Detail} {time} ms");
        Check(checks.Count(x=>x.Item2.Success)>=7,$"HTTPS through the fastest servers: {checks.Count(x=>x.Item2.Success)} of {top.Length}");
    }

    // The same through the window, as a user would do it: paste, add, choose a country while the ping is running.
    // Everything is saved to a temporary folder.
    static void SubscriptionLive()
    {
        Console.OutputEncoding=Encoding.UTF8;
        string link=Environment.GetEnvironmentVariable("MOONLITHE_SUBSCRIPTION")??throw new InvalidOperationException("Set MOONLITHE_SUBSCRIPTION");
        string folder=Path.GetFullPath(Path.Combine(".cache/tests",Guid.NewGuid().ToString("N")));
        var app=new App();app.InitializeComponent();
        var w=new SubscriptionWindow(new SubscriptionStore(folder)){ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0,Width=980,Height=790};
        app.MainWindow=w;Directory.CreateDirectory(".cache/render");
        Exception? error=null;
        void Snap(string name)
        {
            var root=(FrameworkElement)w.Content;
            var image=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);image.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create($".cache/render/{name}.png");png.Save(file);
        }
        async Task Until(Func<bool> ready,string label,int seconds=45)
        {
            var timer=Stopwatch.StartNew();
            while(!ready()){if(timer.Elapsed.TotalSeconds>seconds)throw new Exception("Timeout: "+label+" · "+w.Result.Text);await Task.Delay(40);}
            Check(true,label+$" ({timer.ElapsedMilliseconds} ms)");
        }
        void Click(object? b)=>((Button)b!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Task.Delay(500);
                w.Input.Password=link;Click(w.ImportButton);
                await Until(()=>w.CountryList.Keys.Count>1,"the subscription is added");
                await Task.Delay(3500);Snap("live-ping");
                Check(w.PingButton.Content.ToString()!.StartsWith("Стоп"),"the ping starts by itself: "+w.PingButton.Content);
                Click(w.CountryList.Item("DE"));
                await Task.Delay(900);
                Check(w.PlaceText.Text=="Германия" && w.CountryList.Selected=="DE","a country can be chosen during the test");
                await Until(()=>w.PingButton.Content.ToString()=="Проверить пинг","all servers are measured");
                await Task.Delay(600);
                Check(w.CountryList.Selected=="DE" && w.PlaceText.Text=="Германия","the test keeps the choice made meanwhile: "+w.Selection.Text+" "+w.BigTime.Text);
                Snap("live-country");
                Click(w.CountryList.Item(""));await Task.Delay(900);Snap("live-all");
                Click(w.Test);
                await Until(()=>w.Test.IsEnabled,"the server is checked: "+w.Selection.Text);
                Console.WriteLine(w.Result.Text);
                await Task.Delay(300);
                Click(w.Update);await Until(()=>w.Result.Text.StartsWith("Серверов —"),"the list is updated");
                var saved=new SubscriptionStore(folder).Load()!;
                Check(saved.Nodes.Count==w.CountryList.Keys.Where(k=>k!="").Sum(k=>saved.Nodes.Count(n=>Countries.Of(n).Code==k)) && saved.Automatic && saved.Active,"the choice is saved");
                // The same provider once more, as another subscription next to the first one.
                int alone=saved.Nodes.Count;
                Click(w.More);w.Input.Password=link+"#second";Click(w.ImportButton);
                await Until(()=>w.Tabs.Keys.Count==3,"a second subscription is added: "+string.Join(", ",new[]{"-1","0","1"}.Select(k=>((PlaceTile?)w.Tabs.Item(k))?.Note)));
                await Task.Delay(1500);Snap("live-second");
                Check(w.PingButton.Content.ToString()!.EndsWith("из "+(alone+new SubscriptionStore(folder).Load()!.Parts![1].Count)),"one test for all servers: "+w.PingButton.Content);
                await Until(()=>w.PingButton.Content.ToString()=="Проверить пинг","all subscriptions are measured",58);
                Click(w.Tabs.Item("-1"));await Task.Delay(700);Snap("live-both");
                Console.WriteLine(w.Result.Text);
                Click(w.Update);await Until(()=>w.Update.IsEnabled,"all lists are updated");
                Console.WriteLine(w.Result.Text);
                saved=new SubscriptionStore(folder).Load()!;
                Check(saved.Parts!.Count==2 && saved.Named().Count()>0 && saved.Best!=null,$"both are saved, {saved.Named().Count()} servers for rules of {saved.Nodes.Count}");
                Click(w.More);w.Input.Password=link+"#second";Click(w.ImportButton);
                await Until(()=>w.Result.Text.StartsWith("Эта подписка уже есть"),"the same link again only updates the list");
            }
            catch(Exception e){error=e;}
            finally{w.Close();app.Shutdown();if(Directory.Exists(folder))Directory.Delete(folder,true);}
        };
        app.Run();
        if(error!=null)throw error;
    }
}
