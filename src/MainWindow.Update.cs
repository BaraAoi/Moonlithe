using System.ComponentModel;

namespace Moonlithe;

// The update of Moonlithe itself. It is only looked for by the timer and installed by the button.
public partial class MainWindow
{
    readonly Updater updater=new();

    void InitUpdate()
    {
        AppVersion.Text=Edition.Version;
        AppPanel.Say("Проверь, вышла ли новая версия.");
        AppPanel.Checked+=async ()=>await CheckApp(false);
        AppPanel.Accepted+=async ()=>await InstallApp();
        if(!preview)_=updater.Sweep();
    }

    // False when GitHub did not answer.
    async Task<bool> CheckApp(bool quiet)
    {
        if(AppPanel.Working || preview)return false;
        Release[]? list=null;string? problem=null;
        try{list=await Releases.Recent(Updater.Source,AppPanel.Begin("Спрашиваю GitHub…",false,lifetime.Token));}
        catch(InvalidDataException e){problem=e.Message;}
        catch(OperationCanceledException){}
        finally{AppPanel.End();}
        if(lifetime.IsCancellationRequested)return false;
        AppPanel.Forget();
        if(list!=null)ShowApp(updater,list);
        else if(problem!=null)AppPanel.Say(quiet?"Последняя проверка обновлений не удалась. "+problem:problem,quiet?"Muted":"Warn");
        ShowUpdates();
        return list!=null;
    }

    internal void ShowApp(Updater source,Release[] list)
    {
        try
        {
            if(source.Pick(list) is var (release,asset))
                AppPanel.Offer(release,asset,"Обновить до "+release.Tag.TrimStart('v'),$"Вышла версия {release.Tag.TrimStart('v')}, {Size(asset.Size)}"+
                    (release.Published==default?"":" от "+release.Published.ToLocalTime().ToString("dd.MM.yyyy"))+".");
            else AppPanel.Say(list.Length==0?"Готовых релизов на GitHub пока нет.":"Это самая новая версия.",list.Length==0?"Muted":"Mint");
        }
        catch(InvalidDataException e){AppPanel.Say(e.Message,"Warn");}
    }

    void ShowUpdates()=>UpdateDot.Visibility=ShowIf(AppPanel.Found!=null || ZapretPanel.Found!=null || TelegramPanel.Found!=null && engines.Settings.Telegram.Ready);

    async Task InstallApp()
    {
        if(preview || AppPanel.Working || AppPanel.Found is not var (release,asset))return;
        if(busy || ZapretPanel.Working || TelegramPanel.Working){AppPanel.Say("Дождись, пока закончится другая операция, и повтори.","Warn");return;}
        bool rules=session.Active;
        if(!Confirm($"Обновить Moonlithe до {release.Tag.TrimStart('v')}? После загрузки программа закроется и откроется снова. Правила, подписки и настройки сохранятся."+
            (rules?"\n\nНа это время правила остановятся, соединения с VPN прервутся. Потом Windows снова попросит права администратора.":"")))return;
        string? problem=null;
        try
        {
            var token=AppPanel.Begin($"Загружаю {asset.Name}…",true,lifetime.Token);
            IProgress<double> bar=new Progress<double>(AppPanel.Progress);
            await updater.Fetch(release,asset,bar.Report,token);
            AppPanel.Say("Загружено, SHA-256 совпал с релизом. Запускаю новую версию…");
            // Rules that are being applied right now would be cut in the middle.
            for(int i=0;i<240 && busy;i++)await Task.Delay(500,token);
            if(busy)throw new InvalidDataException("Правила ещё применяются. Повтори обновление, когда они включатся.");
            Busy(true);
            try{await updater.Launch(session.Active);}finally{Busy(false);}
        }
        catch(OperationCanceledException){problem="Загрузка отменена.";}
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException or Win32Exception)
        {problem=e is Win32Exception?"Windows не дала запустить новую версию. Проверь антивирус.":Engines.Brief(e.Message);}
        AppPanel.End();
        if(problem==null){AppPanel.Forget();AppPanel.Say("Закрываюсь, чтобы заменить файлы…");ExitApp();}
        else Restore(AppPanel,release,asset,problem);
    }
}
