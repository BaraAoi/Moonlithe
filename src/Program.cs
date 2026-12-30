using System.Windows;
using System.Windows.Threading;

namespace Moonlithe;

internal static class Program
{
    static int ShowSubscriptions(bool otherVersion=false)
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
        var dialog=new SubscriptionWindow();
        if(otherVersion)dialog.Result.Text="Другая версия Moonlithe уже работает. Здесь доступна подписка. Для запуска нового главного окна выйди из старой версии через трей.";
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

        using var mutex=new Mutex(true,@"Local\Moonlithe.Desktop",out bool first);
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Moonlithe.Show");
        if(!first)
        {
            if(!args.Contains("--tray") && !EventWaitHandle.TryOpenExisting(@"Local\Moonlithe.HasSubscriptions",out var _))
                return ShowSubscriptions(true);
            show.Set();return 0;
        }
        using var capable=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\Moonlithe.HasSubscriptions");
        try
        {
            var app=new App();app.InitializeComponent();
            var settings=Vault.Read(Vault.DefaultPath);
            var main=new MainWindow(settings);
            app.MainWindow=main;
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
