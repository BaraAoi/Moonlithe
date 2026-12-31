using Moonlithe;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Button=System.Windows.Controls.Button;

internal static partial class Tests
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,uint message,nint first,nint second);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out Box box);
    [StructLayout(LayoutKind.Sequential)] struct Box{public int Left,Top,Right,Bottom;}

    static void Capture(Window w,string name)
    {
        IntPtr handle=new WindowInteropHelper(w).Handle;
        GetWindowRect(handle,out var b);
        using var image=new System.Drawing.Bitmap(b.Right-b.Left,b.Bottom-b.Top);
        using(var g=System.Drawing.Graphics.FromImage(image)){IntPtr dc=g.GetHdc();PrintWindow(handle,dc,2);g.ReleaseHdc(dc);}
        image.Save(".cache/render/live-"+name+".png",System.Drawing.Imaging.ImageFormat.Png);
    }

    // Manual: a real window with animations. No network, settings or tray icon.
    static void ShowWindow()
    {
        var app=new App();app.InitializeComponent();
        string engines=Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"));
        var w=new MainWindow(Settings.Factory(),true,new EngineStore(engines)){ShowActivated=false};
        app.MainWindow=w;
        Directory.CreateDirectory(".cache/render");
        void Shot(string name)=>Capture(w,name);
        Exception? error=null;
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Task.Delay(700);Shot("main");
                foreach(var (page,name) in new[]{(1,"server"),(4,"engines"),(2,"check"),(3,"settings"),(0,"back")})
                {
                    w.ShowPage(page);await Task.Delay(60);Shot(name+"-moving");await Task.Delay(500);Shot(name);
                    Check(Math.Abs(((System.Windows.Controls.Panel)w.NavRules.Parent).Children.Cast<Button>().Single(b=>b.Tag as string==page.ToString())
                        .TranslatePoint(new System.Windows.Point(),w.NavMark).Y)<.5,"highlight reached "+name);
                }
                var picker=PickerOf(w.Rows.Children[2]);
                FindButton(picker,Ui.Label(Route.Vpn))!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(70);Shot("mode-moving");await Task.Delay(500);Shot("mode");
                w.OpenEdit(null);await Task.Delay(50);Shot("dialog-moving");await Task.Delay(500);Shot("dialog");
            }
            catch(Exception e){error=e;}
            finally{w.Close();app.Shutdown();}
        };
        app.Run();
        if(error!=null)throw error;
    }

    // Manual: films every frame of a press, into .cache/render/press-*.png. The window stays outside the screen and
    // is never activated. A press focuses the button first, as a click of the mouse does.
    static void FilmPresses()
    {
        var app=new App();app.InitializeComponent();
        string engines=Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"));
        var w=new MainWindow(Settings.Factory(),true,new EngineStore(engines)){ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0};
        app.MainWindow=w;Directory.CreateDirectory(".cache/render");
        Exception? error=null;
        async Task Press(string name,System.Windows.Controls.Primitives.ButtonBase b,FrameworkElement area)
        {
            var film=Film(w,area,name);
            await Task.Delay(40);
            b.Focus();
            var pressed=typeof(System.Windows.Controls.Primitives.ButtonBase).GetProperty("IsPressed")!.GetSetMethod(true)!;
            pressed.Invoke(b,[true]);await Task.Delay(70);
            bool focus=b.IsKeyboardFocused;
            var timer=Stopwatch.StartNew();
            pressed.Invoke(b,[false]);
            if(b is System.Windows.Controls.CheckBox c)c.IsChecked=c.IsChecked!=true;
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Console.WriteLine($"{name}: handler {timer.ElapsedMilliseconds} ms, {await film}");
            Check(focus && !FocusRing.GetShown(b),name+" has the focus, without an outline"+(w.IsActive?"":", but another window is active"));
        }
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Task.Delay(700);
                ModePicker Row(int i)=>PickerOf(w.Rows.Children[i]);
                Button In(ModePicker p,Route mode)=>FindButton(p,Ui.Label(mode))!;
                await Press("global-dpi",In(w.GlobalMode,Route.Dpi),w.GlobalMode);
                await Press("global-vpn",In(w.GlobalMode,Route.Vpn),w.GlobalMode);
                await Press("global-direct",In(w.GlobalMode,Route.Direct),w.GlobalMode);
                await Press("row-vpn",In(Row(1),Route.Vpn),Row(1));
                await Press("row-direct",In(Row(1),Route.Direct),Row(1));
                await Press("menu",w.NavSettings,(FrameworkElement)w.NavRules.Parent);
                await Press("switch",w.TrayOption,w.TrayOption);
                // An icon moves once when the pointer comes to its button, then stands still again.
                T? Part<T>(DependencyObject o) where T:DependencyObject
                {
                    if(o is T found)return found;
                    for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(o);i++)if(Part<T>(System.Windows.Media.VisualTreeHelper.GetChild(o,i)) is T inner)return inner;
                    return null;
                }
                void Pointer(UIElement to,RoutedEvent what)=>to.RaiseEvent(new System.Windows.Input.MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=what});
                foreach(var (name,button) in new[]{("hover-routes",(FrameworkElement)w.NavRules),("hover-gear",w.NavSettings),("hover-button",w.StrategyButton)})
                {
                    var icon=Part<Glyph>(button)!;
                    var film=Film(w,button,name);await Task.Delay(30);
                    Pointer(button,Mouse.MouseEnterEvent);await Task.Delay(120);
                    bool moved=(double)icon.GetValue(Glyph.ClockProperty)>0 || (double)icon.GetValue(Glyph.HoldProperty)>0;
                    Console.WriteLine(name+": "+await film);
                    Pointer(button,Mouse.MouseLeaveEvent);await Task.Delay(700);
                    Check(moved && (double)icon.GetValue(Glyph.ClockProperty)<0 && (double)icon.GetValue(Glyph.HoldProperty)==0,name+" moves once and rests");
                }
                async Task Turn(string name,FrameworkElement area,Action what){var film=Film(w,area,name);await Task.Delay(30);what();Console.WriteLine(name+": "+await film);await Task.Delay(700);}
                // Real frames of the window, without the cost of filming them.
                async Task<string> Pace(int ms,Action<int> each)
                {
                    var times=new List<double>();TimeSpan last=default;int n=0;
                    void Tick(object? o,EventArgs e){var now=((System.Windows.Media.RenderingEventArgs)e).RenderingTime;if(now==last)return;if(last!=default)times.Add((now-last).TotalMilliseconds);last=now;each(n++);}
                    System.Windows.Media.CompositionTarget.Rendering+=Tick;await Task.Delay(ms);System.Windows.Media.CompositionTarget.Rendering-=Tick;
                    times.Sort();
                    return $"{times.Count} frames in {ms} ms, median {times[times.Count/2]:0.0} ms, slowest {times[^1]:0.0} ms";
                }
                w.ShowPage(0);await Task.Delay(600);
                Console.WriteLine("pace, the page at rest: "+await Pace(600,_=>{}));
                Console.WriteLine("pace, the list scrolls: "+await Pace(800,n=>w.ListScroll.ScrollToVerticalOffset(n%60)));
                w.subscription=DemoWorld() with {Area="NL"};w.ShowSubscription();w.ShowPage(3);await Task.Delay(500);
                await Turn("page-routes",w.ContentGrid,()=>w.ShowPage(0));
                await Turn("page-server",w.ContentGrid,()=>w.ShowPage(1));
                // The map on the page of the server turns after the hand and stays fast.
                Check(w.InputHitTest(w.Earth.TranslatePoint(new(w.Earth.ActualWidth*.7,150),w))==w.Earth,"the map answers the pointer");
                Console.WriteLine("pace, the map turns: "+await Pace(1200,n=>{if(n==0){w.subscription=w.subscription! with {Area="JP"};w.ShowSubscription();}}));
                // Messages to this window only. The real pointer and keyboard are not involved.
                IntPtr handle=new WindowInteropHelper(w).Handle;
                async Task Tab(){PostMessage(handle,0x100,9,0x000F0001);PostMessage(handle,0x101,9,unchecked((nint)0xC00F0001));await Task.Delay(120);}
                string Last()=>InputManager.Current.MostRecentInputDevice?.GetType().BaseType?.Name??"none";
                w.NavServer.Focus();await Tab();
                Check(w.NavEngines.IsKeyboardFocused && FocusRing.GetShown(w.NavEngines),"Tab moves the focus and shows the outline, last input "+Last());
                // Windows sends clicks only from the real pointer. WPF stores the device in the same way on every press.
                typeof(InputManager).GetProperty("MostRecentInputDevice")!.GetSetMethod(true)!.Invoke(InputManager.Current,[Mouse.PrimaryDevice]);
                w.NavCheck.Focus();
                Check(w.NavCheck.IsKeyboardFocused && !FocusRing.GetShown(w.NavCheck) && !FocusRing.GetShown(w.NavEngines),"a click moves the focus and shows no outline, last input "+Last());
                await Tab();
                Check(w.NavSettings.IsKeyboardFocused && FocusRing.GetShown(w.NavSettings),"Tab after a click shows the outline again, last input "+Last());
            }
            catch(Exception e){error=e;}
            finally{w.Close();app.Shutdown();}
        };
        app.Run();
        if(error!=null)throw error;
    }
    // Manual: the landscape of the first page, into .cache/render/night.png, and what its motion costs.
    static void FilmNight()
    {
        var app=new App();app.InitializeComponent();
        string engines=Path.Combine(".cache/tests",Guid.NewGuid().ToString("N"));
        var w=new MainWindow(Settings.Factory(),true,new EngineStore(engines)){ShowActivated=false,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0};
        app.MainWindow=w;Directory.CreateDirectory(".cache/render");
        Exception? error=null;
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Task.Delay(900);
                var root=(FrameworkElement)w.Content;var hero=w.Hero;
                var at=hero.TranslatePoint(new(),root);int wide=(int)hero.ActualWidth,high=(int)hero.ActualHeight;
                var shots=new List<(string Name,BitmapSource Image,byte[] Raw)>();
                void Shot(string name)
                {
                    var whole=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);whole.Render(root);
                    var part=new CroppedBitmap(whole,new((int)at.X,(int)at.Y,wide,high));var raw=new byte[wide*high*4];part.CopyPixels(raw,wide*4,0);
                    shots.Add((name,part,raw));
                }
                bool Same(int a,int b)=>shots[a].Raw.AsSpan().SequenceEqual(shots[b].Raw);
                var night=w.Landscape;
                Shot("background");await Task.Delay(400);Shot("background, later");
                Check(Same(0,1) || w.IsActive,"the scene stands still while the window is in the background");
                night.Always=true;
                foreach(int second in new[]{3,14,26,38,50,75}){night.Jump(second);await Task.Delay(90);Shot(second+" s");}
                Check(!Same(2,4),"the scene lives in an open window");
                night.Jump(75);
                foreach(var (name,to) in new[]{("pointer on the left",new System.Windows.Point(-1,-.6)),("pointer on the right",new(1,.8)),("pointer away",new())})
                {night.Look(to);await Task.Delay(1300);Shot(name);}
                night.Active=true;
                foreach(int ms in new[]{150,250,900}){await Task.Delay(ms);Shot("on, +"+ms+" ms");}
                night.Active=false;await Task.Delay(1300);

                async Task<string> Cost(string name)
                {
                    using var me=Process.GetCurrentProcess();var before=me.TotalProcessorTime;var timer=Stopwatch.StartNew();
                    await Task.Delay(3500);me.Refresh();
                    return $"{name}: {(me.TotalProcessorTime-before).TotalMilliseconds/timer.ElapsedMilliseconds*100:0.0}% of one core";
                }
                night.Always=false;await Task.Delay(300);Console.WriteLine(await Cost("standing still"));
                night.Always=true;Console.WriteLine(await Cost("alive"));
                int n=0;void Wave(object? o,EventArgs e){n++;night.Look(new(Math.Sin(n/20d),Math.Cos(n/27d)));}
                System.Windows.Media.CompositionTarget.Rendering+=Wave;Console.WriteLine(await Cost("under a moving pointer")+", "+n/3.5+" frames per second");
                System.Windows.Media.CompositionTarget.Rendering-=Wave;

                var sheet=new System.Windows.Media.DrawingVisual();
                using(var dc=sheet.RenderOpen())
                {
                    dc.DrawRectangle(System.Windows.Media.Brushes.Black,null,new(0,0,2000,4000));
                    for(int i=0;i<shots.Count;i++)
                    {
                        double x=i%2*(wide+8),y=i/2*(high+20);
                        dc.DrawText(new(shots[i].Name,System.Globalization.CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,new("Segoe UI"),12,System.Windows.Media.Brushes.White,1),new(x+4,y+1));
                        dc.DrawImage(shots[i].Image,new(x,y+18,wide,high));
                    }
                }
                var all=new RenderTargetBitmap(2*(wide+8),(shots.Count+1)/2*(high+20),96,96,System.Windows.Media.PixelFormats.Pbgra32);all.Render(sheet);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(all));
                using var file=File.Create(".cache/render/night.png");png.Save(file);
            }
            catch(Exception e){error=e;}
            finally{w.Close();app.Shutdown();}
        };
        app.Run();
        if(error!=null)throw error;
    }
    // Manual: the same for the choice of a country, into .cache/render/press-country-*.png.
    static void FilmCountries()
    {
        var app=new App();app.InitializeComponent();
        var w=new SubscriptionWindow(null,DemoWorld(),true){ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=0,Width=980,Height=790};
        app.MainWindow=w;Directory.CreateDirectory(".cache/render");
        Exception? error=null;
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Task.Delay(900);
                async Task Pick(string name,GlideList list,string key,FrameworkElement area)
                {
                    var film=Film(w,area,name);await Task.Delay(40);
                    var timer=Stopwatch.StartNew();
                    ((Button)list.Item(key)!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Console.WriteLine($"{name}: handler {timer.ElapsedMilliseconds} ms, {await film}");
                    await Task.Delay(250);
                }
                await Pick("country-map",w.CountryList,"DE",w.Stage);
                await Pick("country-far",w.CountryList,"JP",w.Stage);
                await Pick("country-tiles",w.CountryList,"SE",w.CountryScroll);
                await Pick("country-servers",w.CountryList,"NL",w.ServerScroll);
                await Pick("country-server",w.ServerList,"5",w.ServerScroll);
                await Pick("country-all",w.CountryList,"",w.ServerScroll);
                Check(w.PlaceText.Text=="Россия" && w.CountryList.Selected=="","the last choice is shown");
            }
            catch(Exception e){error=e;}
            finally{w.Close();app.Shutdown();}
        };
        app.Run();
        if(error!=null)throw error;
    }
    static async Task<string> Film(Window w,FrameworkElement area,string name)
    {
        const int pad=8,ms=700;
        var root=(FrameworkElement)w.Content;var at=area.TranslatePoint(new(-pad,-pad),root);
        int left=Math.Max(0,(int)at.X),top=Math.Max(0,(int)at.Y);
        var part=new Int32Rect(left,top,Math.Min((int)area.ActualWidth+pad*2,(int)root.ActualWidth-left),Math.Min(Math.Min((int)area.ActualHeight,232)+pad*2,(int)root.ActualHeight-top));
        var frames=new List<(long Ms,BitmapSource Image)>();byte[] last=[];int taken=0;long gap=0,before=0;
        var clock=Stopwatch.StartNew();var done=new TaskCompletionSource();
        void Frame(object? sender,EventArgs e)
        {
            long now=clock.ElapsedMilliseconds;gap=Math.Max(gap,now-before);before=now;taken++;
            var whole=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);whole.Render(root);
            var image=new CroppedBitmap(whole,part);var raw=new byte[part.Width*part.Height*4];image.CopyPixels(raw,part.Width*4,0);
            if(!raw.AsSpan().SequenceEqual(last))
            {
                last=raw;var kept=BitmapSource.Create(part.Width,part.Height,96,96,System.Windows.Media.PixelFormats.Pbgra32,null,raw,part.Width*4);kept.Freeze();frames.Add((now,kept));
            }
            if(now>ms){System.Windows.Media.CompositionTarget.Rendering-=Frame;done.TrySetResult();}
        }
        System.Windows.Media.CompositionTarget.Rendering+=Frame;await done.Task;
        int columns=Math.Max(1,1100/(part.Width+8)),shown=Math.Min(frames.Count,columns*(part.Height>150?4:12));
        var sheet=new System.Windows.Media.DrawingVisual();
        using(var dc=sheet.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.Black,null,new(0,0,2000,4000));
            for(int i=0;i<shown;i++)
            {
                double x=i%columns*(part.Width+8),y=i/columns*(part.Height+20);
                dc.DrawText(new(frames[i].Ms+" ms",System.Globalization.CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,new("Segoe UI"),12,System.Windows.Media.Brushes.White,1),new(x+4,y+1));
                dc.DrawImage(frames[i].Image,new(x,y+18,part.Width,part.Height));
            }
        }
        var all=new RenderTargetBitmap(columns*(part.Width+8),(shown+columns-1)/columns*(part.Height+20),96,96,System.Windows.Media.PixelFormats.Pbgra32);all.Render(sheet);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(all));
        using var file=File.Create($".cache/render/press-{name}.png");png.Save(file);
        return $"{taken} frames, {frames.Count} different, longest gap {gap} ms";
    }

    // Manual: the engines page with a real download, as a user would do it. Files stay in a temporary folder.
    static void EnginesWindow()
    {
        var app=new App();app.InitializeComponent();
        string engines=Path.GetFullPath(Path.Combine(".cache/tests","window-"+Guid.NewGuid().ToString("N")));
        var settings=Settings.Factory();settings.CloseToTray=false;
        settings.Rules.Insert(0,Rule.Create("Проводник","explorer.exe",Route.Direct));
        var store=new EngineStore(engines);
        var w=new MainWindow(settings,false,store){ShowActivated=false};
        app.MainWindow=w;
        Exception? error=null;
        async Task Until(Func<bool> ready,string label,int seconds=45)
        {
            var timer=Stopwatch.StartNew();
            while(!ready()){if(timer.Elapsed.TotalSeconds>seconds)throw new Exception("Timeout: "+label+" · "+w.TelegramStatus.Text+" · "+w.TelegramPanel.Status.Text);await Task.Delay(50);}
            Check(true,label+$" ({timer.ElapsedMilliseconds} ms)");
        }
        void Click(System.Windows.Controls.Primitives.ButtonBase b)=>b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        app.Startup+=async (_,_)=>{
            try
            {
                w.Show();await Until(()=>AppIcons.Get("explorer.exe")!=null,"icon of a running program");
                await Task.Delay(300);Capture(w,"icons");
                w.ShowPage(4);
                Click(w.ZapretPanel.Check);Click(w.TelegramPanel.Check);
                await Until(()=>!w.ZapretPanel.Working && !w.TelegramPanel.Working && w.TelegramPanel.Found!=null,"GitHub answered");
                Console.WriteLine(w.ZapretPanel.Status.Text);Console.WriteLine(w.TelegramPanel.Status.Text);
                Capture(w,"found");
                Click(w.TelegramPanel.Action);
                await Task.Delay(400);Capture(w,"loading");
                Click(w.TelegramPanel.Action);
                await Until(()=>!w.TelegramPanel.Working,"download cancelled or finished");
                Console.WriteLine(w.TelegramPanel.Status.Text);
                if(w.TelegramPanel.Found!=null)Click(w.TelegramPanel.Action);
                await Until(()=>w.TelegramStatus.Text.StartsWith("Работает"),"downloaded and running",60);
                await Task.Delay(500);Capture(w,"running");
                Check(w.TelegramActions.Visibility==Visibility.Visible && w.TelegramSwitch.IsChecked==true && w.TelegramCopy.IsEnabled,"link can be opened and copied");
                w.TelegramSwitch.IsChecked=false;Click(w.TelegramSwitch);
                await Until(()=>w.TelegramStatus.Text=="Выключен","switched off");
                w.TelegramSwitch.IsChecked=true;Click(w.TelegramSwitch);
                await Until(()=>w.TelegramStatus.Text.StartsWith("Работает"),"switched on again");
                var timer=Stopwatch.StartNew();
                var closed=new TaskCompletionSource();w.Closed+=(_,_)=>closed.SetResult();
                w.Close();await closed.Task;
                Check(Process.GetProcessesByName("TgWsProxy").Length==0,$"proxy closed with the window ({timer.ElapsedMilliseconds} ms)");
                Check(new EngineStore(engines).Settings is {TelegramOn:true,Telegram.Ready:true},"will start with Moonlithe next time");
            }
            catch(Exception e){error=e;}
            finally{w.Cleanup();app.Shutdown();}
        };
        app.Run();
        EngineStore.Patiently(()=>{if(Directory.Exists(engines))Directory.Delete(engines,true);}).GetAwaiter().GetResult();
        if(error!=null)throw error;
    }

    // Manual: real releases from GitHub, then the real proxy is started and closed as its tray menu does.
    static async Task EnginesLive()
    {
        string root=Path.GetFullPath(Path.Combine(".cache/tests","live-"+Guid.NewGuid().ToString("N")));
        try
        {
            var store=new EngineStore(root);
            var zapret=await Releases.Find(EngineStore.ZapretSource,default);
            var archive=EngineStore.PickZapret(zapret);
            Console.WriteLine($"zapret {zapret.Tag} {archive.Name} {archive.Size} {archive.Sha} built-in={archive.Sha==Zapret.BuiltInSha}");
            // The download itself, also when the latest release is the built-in one.
            string zip=Path.Combine(root,"check.zip");
            await Releases.Download(archive,zip,ZapretPackage.MaxArchive,null,default);
            var package=ZapretPackage.Install(zip,root);
            Check(package.Strategies.Length>0,$"zapret {zapret.Tag} from GitHub: {package.Strategies.Length} strategies");

            var release=await Releases.Find(EngineStore.TelegramSource,default);
            var asset=EngineStore.PickTelegram(release);
            Console.WriteLine($"tg-ws-proxy {release.Tag} {asset.Name} {asset.Size} {asset.Sha}");
            await store.FetchTelegram(release,asset,()=>Task.CompletedTask,null,default);
            using var proxy=new TelegramProxy(store.TelegramFolder);
            if(proxy.External){Console.WriteLine("Another TG WS Proxy is running. Start skipped.");return;}
            var timer=Stopwatch.StartNew();
            var address=await proxy.Start(store.Settings.Telegram.Sha,default);
            Check(proxy.Running && !proxy.External,$"proxy answers on port {address.Port} after {timer.ElapsedMilliseconds} ms");
            Check(proxy.Read()==address,"the program kept our settings");
            await Task.Delay(1500);
            string[] unpacked=Directory.GetDirectories(Path.GetTempPath(),"_MEI*");
            timer.Restart();
            await proxy.Stop();
            Check(!proxy.Running && timer.ElapsedMilliseconds<5900,$"closed by itself in {timer.ElapsedMilliseconds} ms");
            Check(Process.GetProcessesByName("TgWsProxy").Length==0,"no process left");
            Check(Directory.GetDirectories(Path.GetTempPath(),"_MEI*").Length<unpacked.Length,"temporary files of the program removed");
            Console.WriteLine($"_MEI folders before {unpacked.Length}, after {Directory.GetDirectories(Path.GetTempPath(),"_MEI*").Length}");
            await proxy.Start(store.Settings.Telegram.Sha,default);
            timer.Restart();
            await store.FetchTelegram(release,asset,proxy.Stop,null,default);
            Check(!proxy.Running,$"running proxy replaced in {timer.ElapsedMilliseconds} ms");
            timer.Restart();
            var again=await proxy.Start(store.Settings.Telegram.Sha,default);
            Check(again==address,$"same address after restart, {timer.ElapsedMilliseconds} ms");
            timer.Restart();
            await proxy.Stop();
            Check(timer.ElapsedMilliseconds<7900,$"closed by itself right after a start in {timer.ElapsedMilliseconds} ms");
        }
        finally{await EngineStore.Patiently(()=>{if(Directory.Exists(root))Directory.Delete(root,true);});}
    }
}
