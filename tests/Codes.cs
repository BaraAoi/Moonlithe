using Moonlithe;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ZXing;
using ZXing.QrCode;

internal static partial class Tests
{
    // The writer of the same library draws the codes. Distortion, colours and the layout around them are ours.
    static (byte[] Data,int Size) Code(string text,int size,bool dark=false)
    {
        var writer=new BarcodeWriterPixelData{Format=BarcodeFormat.QR_CODE,Options=new QrCodeEncodingOptions{Width=size,Height=size,Margin=2,CharacterSet="UTF-8"}};
        var made=writer.Write(text);
        if(dark)for(int i=0;i<made.Pixels.Length;i++)if(i%4!=3)made.Pixels[i]=(byte)(made.Pixels[i]>127?32:228);
        return (made.Pixels,made.Width);
    }
    // A screen with windows of different brightness, text-like noise and codes on it.
    static byte[] Desk(int width,int height,params (string Text,int X,int Y,int Size,bool Dark)[] codes)
    {
        var random=new Random(7);
        var screen=new byte[width*height*4];
        for(int y=0;y<height;y++)for(int x=0;x<width;x++)
        {
            byte tone=(byte)(x<width/2?28:240);
            if(y%18<9 && x%97<70 && random.Next(3)==0)tone=(byte)(255-tone);
            for(int c=0;c<3;c++)screen[(y*width+x)*4+c]=tone;
        }
        foreach(var code in codes)
        {
            var (data,size)=Code(code.Text,code.Size,code.Dark);
            for(int y=0;y<size;y++)Array.Copy(data,y*size*4,screen,((code.Y+y)*width+code.X)*4,size*4);
        }
        return screen;
    }

    static void Codes()
    {
        const string link="https://sub.example.org/s/тест?key=abc&x=1";
        string server=SampleUri("Амстердам","nl.example.org"),conf="[Interface]\nPrivateKey = "+Convert.ToBase64String(new byte[32].Select((_,i)=>(byte)(i+1)).ToArray())+
            "\nAddress = 10.0.0.2/32\n\n[Peer]\nPublicKey = "+Convert.ToBase64String(new byte[32].Select((_,i)=>(byte)(i+9)).ToArray())+"\nAllowedIPs = 0.0.0.0/0\nEndpoint = wg.example.org:51820";
        string One(byte[] screen,int w,int h){var found=QrCode.Read(screen,w,h);return found.Length==1?found[0]:$"{found.Length} codes";}
        var clock=System.Diagnostics.Stopwatch.StartNew();
        Check(One(Desk(2560,1440,(link,1700,600,320,false)),2560,1440)==link,$"a code on a full screen, {clock.ElapsedMilliseconds} ms");
        Check(One(Desk(1920,1080,(link,90,200,260,true)),1920,1080)==link,"light on dark");
        Check(One(Desk(1920,1080,(server,300,300,360,false)),1920,1080)==server,"the key of a server");
        Check(One(Desk(1920,1080,(conf,300,300,420,false)),1920,1080)==conf,"a WireGuard configuration");
        Check(One(Desk(1920,1080,(new string('я',300),900,100,700,false)),1920,1080)==new string('я',300),"a dense code with Russian text");
        Check(QrCode.Read(Desk(1920,1080,(link,100,100,300,false),(server,1200,500,360,false)),1920,1080).Order().SequenceEqual(new[]{link,server}.Order()),"two codes on one screen");
        clock.Restart();
        Check(QrCode.Read(Desk(3840,2160),3840,2160).Length==0,$"no code on a 4K screen, {clock.ElapsedMilliseconds} ms");
        Check(QrCode.Read([],0,0).Length==0 && QrCode.Read(new byte[100],2000,2000).Length==0 && QrCode.Read(new byte[4],1,1).Length==0,"an empty or cut picture");

        var one=QrCode.Pick([server,"https:broken","просто текст","WIFI:S:home;T:WPA;P:secret;;"],"на экране");
        Check(one.Text==server && one.About.Contains("Амстердам") && one.About.Contains("nl.example.org"),"other codes on the screen do not get in the way: "+one.About);
        Check(QrCode.Pick([link],"на экране").About.EndsWith("sub.example.org") && !QrCode.Pick([link],"на экране").About.Contains("abc"),"the question names the site, not the secret");
        Check(QrCode.Pick([conf],"на экране").Text.Contains("[Interface]"),"a configuration is accepted");
        Throws(()=>QrCode.Pick([],"на экране"),"no code");Throws(()=>QrCode.Pick(["WIFI:S:home;;"],"на экране"),"a code about something else");
        Throws(()=>QrCode.Pick([link,server],"на экране"),"two codes that fit");

        string folder=Directory.CreateDirectory(".cache/tests").FullName,file=Path.Combine(folder,Guid.NewGuid().ToString("N")+".png");
        try
        {
            var (data,size)=Code(link,300);
            var picture=System.Windows.Media.Imaging.BitmapSource.Create(size,size,96,96,System.Windows.Media.PixelFormats.Bgra32,null,data.Select((v,i)=>i%4==3 && data[i-1]>127?(byte)0:v).ToArray(),size*4);
            using(var stream=File.Create(file)){var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));png.Save(stream);}
            Check(QrCode.ReadPicture(file) is [link],"a transparent picture");
            File.WriteAllText(file,"no picture");Throws(()=>QrCode.ReadPicture(file),"a file that is no picture");
        }
        finally{File.Delete(file);}
        NamesAndOrder();
    }

    static void NamesAndOrder()
    {
        var home=DemoWorld();var work=DemoWork();
        var three=Two(home,work).Add(Demo());
        var manual=three with {Automatic=false,Index=26,Only=null};
        var named=manual.Rename(1,"  Для работы  ");named.Validate();
        Check(named.Parts![1] is {Title:"Для работы",OwnTitle:true} && named.Index==26 && ReferenceEquals(named.Nodes,manual.Nodes) && !named.Parts[0].OwnTitle,"a name of one's own");
        Check(ReferenceEquals(named.Rename(1," "),named) && named.Rename(0,"Для работы").Parts![0].Title=="Для работы 2" && home.Rename(0,"Дом") is {Title:"Дом",OwnTitle:true},"empty and repeated names");
        var fresh=work with {Title="Новое имя у провайдера",Nodes=[..work.Nodes]};
        Check(named.Put(1,fresh.PreserveSelection(named.Take(1))).Parts![1] is {Title:"Для работы",OwnTitle:true} && manual.Put(1,fresh.PreserveSelection(manual.Take(1))).Parts![1].Title=="Новое имя у провайдера",
            "an update keeps the own name and brings a new one from the provider otherwise");
        Check(named.Drop(0)!.Drop(1) is {Title:"Для работы",OwnTitle:true,Parts:null},"the name stays when the subscription is the only one left");
        Check(!named.Put(1,home,true).Parts![1].OwnTitle,"another link brings another name");

        for(int from=0;from<3;from++)for(int to=0;to<3;to++)
        {
            var limited=three with {Only=1,Area="ES",Automatic=true};
            foreach(var before in new[]{manual,limited})
            {
                var after=before.Move(from,to);after.Validate();
                string Row(Subscription s,int i)=>s.OriginOf(i).Title+s.Nodes[i].Caption+s.Ping!.Ms[i];
                if(after.Parts![to].Title!=before.Parts![from].Title || after.Selected!=before.Selected || after.OriginOf(after.Index)!=before.OriginOf(before.Index) ||
                    (before.Only is int o?before.Parts[o].Title:null)!=(after.Only is int p?after.Parts[p].Title:null) || after.Area!=before.Area ||
                    !Enumerable.Range(0,before.Nodes.Count).Select(i=>Row(before,i)).Order().SequenceEqual(Enumerable.Range(0,after.Nodes.Count).Select(i=>Row(after,i)).Order()))
                    throw new Exception($"FAILED: move {from} to {to}");
            }
        }
        Check(true,"every move keeps the choice, the limits and the ping with their subscription");
        var twins=home.Add(home) with {Automatic=false,Index=30};
        Check(twins.Move(0,1) is {Index:6} swapped && swapped.OriginOf(6).Title=="Моя подписка 2","the same server in two subscriptions is not mixed up");
        string single=System.Text.Json.JsonSerializer.Serialize(home);
        Check(!single.Contains("OwnTitle"),"files without own names stay as they were");
    }

    static void OrderRender()
    {
        var app=System.Windows.Application.Current??new App();if(app is App own)own.InitializeComponent();
        var w=new SubscriptionWindow(null,Two().Add(Demo() with {Title="Запасная"}),true);
        var root=(FrameworkElement)w.Content;
        void Snap(string file,int x=978,int y=788)=>Shoot(root,file,x,y);
        void Press(FrameworkElement? b)=>b!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        PlaceTile Of(string key)=>(PlaceTile)w.Tabs.Item(key)!;
        Snap("order-before");
        Check(w.NameButton.Visibility==Visibility.Collapsed,"all together have no name to change");
        Press(w.Tabs.Item("1"));Snap("name-button");
        Check(w.NameButton.Visibility==Visibility.Visible,"one of them has");
        Press(w.NameButton);w.NameBox.Text="Для работы";Snap("name-edit");Snap("name-edit-small",818,618);
        Check(w.NameBox.Visibility==Visibility.Visible && w.TitleText.Visibility==Visibility.Collapsed && w.NameButton.Visibility==Visibility.Collapsed,"the name turns into a field");
        w.NameBox.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,w.NameBox,w){RoutedEvent=Keyboard.LostKeyboardFocusEvent});
        Snap("name-done");
        Check(w.TitleText.Text=="Для работы" && w.TitleText.Visibility==Visibility.Visible && Of("1").Title=="Для работы" && w.Result.Text.Contains("«Для работы»"),"leaving the field keeps the name");
        var tile=w.Tabs.Item("1");
        w.Arrange(1,0);Snap("order-after");
        Check(ReferenceEquals(w.Tabs.Item("0"),tile) && w.Tabs.Selected=="0" && w.TitleText.Text=="Для работы" && w.Tabs.Keys.SequenceEqual(new[]{"-1","0","1","2"}) && Of("1").Title=="Моя подписка","the tile moves, the shown subscription stays");
        Press(w.Tabs.Item("1"));Check(w.TitleText.Text=="Моя подписка","a moved tile opens its own subscription");
        Check(w.Tabs.Near(new System.Windows.Point(5,5))==0 && w.Tabs.Near(new System.Windows.Point(w.Tabs.ActualWidth-5,5))==w.Tabs.Keys.Count-1,"the place under the mouse");
        Press(w.More);Snap("import-screen");Snap("import-screen-small",818,618);
        Check(w.ScreenButton.IsVisible||w.ScreenButton.Visibility==Visibility.Visible,"a QR code from the screen");
        w.Close();
    }
}
