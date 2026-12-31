using System.Windows;
using System.Windows.Threading;

namespace Moonlithe;

public static class Edition
{
    public const string Name="Moonlithe Ice Beta";
    public static string Version {get;}=FileVersionInfo.GetVersionInfo(typeof(Edition).Assembly.Location).ProductVersion!;
    public static string Title=>Name+" "+Version;
}

internal static class Program
{
    static int ShowSubscriptions()
    {
        using var editor=new Mutex(true,SubscriptionStore.EditorLock,out bool available);
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Moonlithe.ShowSubscriptions",out bool created);
        if(!available)
        {
            if(!created)show.Set();
            else MessageBox.Show("Уже открыто окно подписки. Закрой его кнопкой «Готово» и снова запусти новую версию.",
                "Moonlithe",MessageBoxButton.OK,MessageBoxImage.Information);
            return 0;
        }
        var manager=new App();manager.InitializeComponent();
        new SubscriptionStore().Adopt();
        var dialog=new SubscriptionWindow();
        var waiter=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>dialog.Dispatcher.BeginInvoke(()=>{
            if(dialog.WindowState==WindowState.Minimized)dialog.WindowState=WindowState.Normal;
            dialog.Activate();
        }),null,-1,false);
        try{return manager.Run(dialog);}finally{waiter.Unregister(null);}
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==3 && args[0]=="--network" && int.TryParse(args[2],out var pid))
            return Session.Serve(args[1],pid).GetAwaiter().GetResult();

        if(args is ["--subscriptions"])return ShowSubscriptions();
        if(args is ["--edge"])
        {
            try{new SubscriptionStore().Adopt();return EdgeSites.Run();}
            catch(Exception e)
            {
                MessageBox.Show(e is InvalidOperationException?Engines.Brief(e.Message):"Не удалось открыть отдельное окно. Проверь подписку.",
                    "Moonlithe · Edge",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 1;
            }
        }

        // Explicit handover only. Wait for the user to exit the old UI. Never
        // kill a process, alter its settings, or start a second network worker.
        bool resume=args is ["--resume-after",_];
        if(resume)
        {
            if(!int.TryParse(args[1],out int oldPid) || oldPid==Environment.ProcessId)return 2;
            try
            {
                using var old=Process.GetProcessById(oldPid);
                if(old.ProcessName!="Moonlithe" || old.SessionId!=Process.GetCurrentProcess().SessionId ||
                    !old.WaitForExit(300000))return 2;
            }
            catch(ArgumentException){return 2;}
        }
        using var mutex=new Mutex(true,@"Local\Moonlithe.Desktop",out bool first);
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Moonlithe.Show");
        if(!first)
        {
            if(!args.Contains("--tray") && !EventWaitHandle.TryOpenExisting(@"Local\Moonlithe.IceBeta3",out var _))
            {
                MessageBox.Show("Уже работает другая версия Moonlithe. Подключение сохранено.\n\nДля перехода на Ice Beta 3 выбери «Выйти» в меню значка Moonlithe в трее и снова запусти этот файл. При выходе VPN отключится.",
                    Edition.Title,MessageBoxButton.OK,MessageBoxImage.Information);
                return 0;
            }
            show.Set();return 0;
        }
        using var capable=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.HasSubscriptions");
        using var strategies=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.HasStrategySelection");
        using var rtc=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.HasRtcProbe");
        using var modules=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.HasModules");
        using var ice=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.IceBeta3");
        try
        {
            var app=new App();app.InitializeComponent();
            // The zapret release comes first: the names of its strategies are checked in the settings.
            var engines=new EngineStore();
            string? damaged=engines.UseInstalledZapret();
            new SubscriptionStore().Adopt();
            var settings=Vault.ReadBeta(Vault.DefaultPath,Vault.StablePath);
            var main=new MainWindow(settings,store:engines);
            if(damaged!=null)main.SetNotice(damaged);
            app.MainWindow=main;
            if(resume)main.Loaded+=Resume;
            async void Resume(object sender,RoutedEventArgs e)
            {
                main.Loaded-=Resume;
                await main.ResumeAfterUpgrade();
            }
            var waiter=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>main.Dispatcher.BeginInvoke(main.Reveal),null,-1,false);
            if(!args.Contains("--tray")||!settings.StartHidden) main.Show();
            try{return app.Run();}finally{waiter.Unregister(null);main.Cleanup();}
        }
        catch(Exception e)
        {
            MessageBox.Show(Engines.Brief(e.GetBaseException().Message)+"\n\nПапка настроек: "+Path.GetDirectoryName(Vault.DefaultPath),
                "Moonlithe",MessageBoxButton.OK,MessageBoxImage.Error);
            return 1;
        }
    }
}
