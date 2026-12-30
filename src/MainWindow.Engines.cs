using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Moonlithe;

public partial class MainWindow
{
    readonly EngineStore engines;
    readonly TelegramProxy telegram;
    readonly DispatcherTimer updateTimer=new(){Interval=TimeSpan.FromMinutes(30)};
    bool telegramBusy,telegramShown;
    string? telegramError;

    void InitEngines()
    {
        ZapretPanel.Link.Text=Or(engines.Settings.Zapret.Link,EngineStore.ZapretSource.ToString());
        TelegramPanel.Link.Text=Or(engines.Settings.Telegram.Link,EngineStore.TelegramSource.ToString());
        TelegramTile.Content=Brands.Tile("Telegram",[],42);
        UpdateOption.IsChecked=engines.Settings.CheckUpdates;
        ZapretPanel.Say("Проверь, есть ли версия новее. Правила при этом не прерываются.");
        ZapretPanel.Checked+=async ()=>await CheckZapret(false);
        ZapretPanel.Accepted+=async ()=>await InstallZapret();
        TelegramPanel.Checked+=async ()=>await CheckTelegram(false);
        TelegramPanel.Accepted+=async ()=>await InstallTelegram();
        ShowEngines();
        if(preview)return;
        engines.Sweep();
        updateTimer.Tick+=async (_,_)=>await CheckUpdates();
        updateTimer.Start();
        // Also runs when the window starts hidden in the tray.
        Dispatcher.InvokeAsync(async ()=>{
            LoadIcons(settings.Rules.Where(r=>Brands.Find(r.Name,r.Targets())==null).SelectMany(r=>r.Apps).ToArray());
            if(engines.Settings.TelegramOn && engines.Settings.Telegram.Ready)await RunTelegram(true);
            await Task.Delay(TimeSpan.FromSeconds(20));
            await CheckUpdates();
        },DispatcherPriority.Background);
    }
    static string Or(string? value,string other)=>string.IsNullOrWhiteSpace(value)?other:value;
    static string Size(long bytes)=>(bytes/1048576d).ToString("0.#")+" МБ";
    static string About(Release r,ReleaseAsset a)=>$"{r.Link.Owner}/{r.Link.Repo}   ·   {a.Name}   ·   {Size(a.Size)}"+
        (r.Published==default?"":"   ·   "+r.Published.ToLocalTime().ToString("dd.MM.yyyy"));

    void ShowEngines()
    {
        var z=engines.Settings.Zapret;
        bool own=Zapret.Package!=null;
        ZapretVersion.Text=own?z.Tag+"  ·  загружен":Zapret.BuiltInVersion+"  ·  встроен";
        ZapretVersion.Foreground=Brush(own?"Lilac":"Muted");
        ZapretReset.Content="Вернуть встроенный "+Zapret.BuiltInVersion;
        ZapretReset.Visibility=ShowIf(z.Ready);
        string count=Ui.Count(Strategies.Names.Length,"стратегия","стратегии","стратегий");
        StrategyNote.Text=$"При включении правил автовыбор сравнивает {count} на выбранных сервисах Discord и YouTube. Вручную можно закрепить одну стратегию и пропустить тест.";
        OriginalOption.Content="Полный профиль zapret-discord-youtube "+(own?z.Tag:Zapret.BuiltInVersion);
        AutomaticDpi.Content="Автовыбор   ·   "+count;
        ShowTelegram();
    }

    void ShowTelegram()
    {
        var t=engines.Settings.Telegram;
        bool ready=t.Ready && File.Exists(TelegramProxy.Program(engines.TelegramFolder)),on=telegram.Running;
        telegramShown=on;
        TelegramPill.Visibility=TelegramSwitch.Visibility=ShowIf(ready);
        TelegramVersion.Text=t.Tag;TelegramVersion.Foreground=Brush("Muted");
        TelegramSwitch.IsChecked=on||telegramBusy && engines.Settings.TelegramOn;
        TelegramSwitch.IsEnabled=!telegramBusy && !TelegramPanel.Working;
        TelegramActions.Visibility=ShowIf(ready && on);
        var address=on?telegram.Read():null;
        TelegramStatus.Foreground=Brush(telegramError!=null?"Warn":on?"Mint":"Muted");
        TelegramStatus.Text=telegramError??(telegramBusy?engines.Settings.TelegramOn?"Запускаю…":"Останавливаю…":
            on?"Работает   ·   "+(address==null?"настройки изменены в программе":$"{address.Host}:{address.Port}"):ready?"Выключен":"Ещё не загружен");
        TelegramStatus.ToolTip=telegramError;
        TelegramOpen.IsEnabled=TelegramCopy.IsEnabled=address!=null;
        if(!ready && TelegramPanel.Found==null && !TelegramPanel.Working && TelegramPanel.Status.Text=="")
            TelegramPanel.Say("Нажми «Проверить», чтобы найти последнюю версию и загрузить её.");
    }

    // False when GitHub did not answer.
    async Task<bool> Check(EnginePanel panel,bool quiet,Func<Release,ReleaseAsset> pick,Action<Release,ReleaseAsset> found)
    {
        if(panel.Working || preview)return false;
        (Release,ReleaseAsset)? result=null;string? problem=null;
        try
        {
            var token=panel.Begin("Спрашиваю GitHub…",false,lifetime.Token);
            var release=await Releases.Find(ReleaseLink.Parse(panel.Link.Text),token);
            result=(release,pick(release));
        }
        catch(InvalidDataException e){problem=e.Message;}
        catch(OperationCanceledException){}
        finally{panel.End();}
        if(lifetime.IsCancellationRequested)return false;
        panel.Forget();
        if(result is var (r,a))found(r,a);
        else if(problem!=null)panel.Say(quiet?"Последняя проверка обновлений не удалась. "+problem:problem,quiet?"Muted":"Warn");
        UpdateDot.Visibility=ShowIf(ZapretPanel.Found!=null || TelegramPanel.Found!=null && engines.Settings.Telegram.Ready);
        ShowTelegram();
        return result!=null;
    }

    Task<bool> CheckZapret(bool quiet)=>Check(ZapretPanel,quiet,EngineStore.PickZapret,(release,asset)=>{
        bool own=Zapret.Package!=null;
        if(asset.Sha==(own?engines.Settings.Zapret.Sha:Zapret.BuiltInSha))
            ZapretPanel.Say($"Версия {release.Tag} уже работает. Новее по этой ссылке нет.","Mint");
        else ZapretPanel.Offer(release,asset,(asset.Sha==Zapret.BuiltInSha?"Вернуть ":"Установить ")+release.Tag,About(release,asset));
    });
    Task<bool> CheckTelegram(bool quiet)=>Check(TelegramPanel,quiet,r=>EngineStore.PickTelegram(r),(release,asset)=>{
        bool ready=engines.Settings.Telegram.Ready && File.Exists(TelegramProxy.Program(engines.TelegramFolder));
        if(ready && asset.Sha==engines.Settings.Telegram.Sha)TelegramPanel.Say($"Версия {release.Tag} уже установлена. Новее по этой ссылке нет.","Mint");
        else TelegramPanel.Offer(release,asset,(ready?"Обновить до ":"Загрузить ")+release.Tag,About(release,asset));
    });

    async Task CheckUpdates()
    {
        var s=engines.Settings;
        if(preview || !s.CheckUpdates || lifetime.IsCancellationRequested || s.Checked>DateTimeOffset.UtcNow.AddDays(-1) && s.Checked<=DateTimeOffset.UtcNow)return;
        // A link typed by hand but not used yet stays as it is.
        bool Idle(EnginePanel panel,EngineState state,ReleaseLink source)=>panel.Found==null && !panel.Working && panel.Link.Text==Or(state.Link,source.ToString());
        bool done=!Idle(ZapretPanel,s.Zapret,EngineStore.ZapretSource) || await CheckZapret(true);
        if(s.Telegram.Ready && Idle(TelegramPanel,s.Telegram,EngineStore.TelegramSource))done&=await CheckTelegram(true);
        // Without an answer the next attempt is in half an hour.
        if(done && !lifetime.IsCancellationRequested){s.Checked=DateTimeOffset.UtcNow;SaveEngines();}
    }
    bool SaveEngines()
    {
        try{engines.Save();return true;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }

    // Asked for every repository except the two known ones.
    bool Trusted(ReleaseLink link,ReleaseLink known,string warning)=>link.SameRepository(known) ||
        Confirm($"Это сборка из стороннего репозитория {link.Owner}/{link.Repo}.\n\n{warning}\n\nSHA-256 подтверждает, что файл совпадает с релизом, но не то, что он безопасен. Продолжить?");

    async Task InstallZapret()
    {
        if(ZapretPanel.Working || ZapretPanel.Found is not var (release,asset))return;
        if(!Trusted(release.Link,EngineStore.ZapretSource,"Её программа и драйвер запускаются с правами администратора."))return;
        ZapretPackage? package;
        try
        {
            var token=ZapretPanel.Begin($"Загружаю {asset.Name}…",true,lifetime.Token);
            // Progress keeps the window thread out of the download loop.
            IProgress<double> bar=new Progress<double>(ZapretPanel.Progress);
            package=await engines.FetchZapret(asset,bar.Report,token);
        }
        catch(OperationCanceledException){ZapretPanel.End();Restore(ZapretPanel,release,asset,"Загрузка отменена.");return;}
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            ZapretPanel.End();Restore(ZapretPanel,release,asset,Engines.Brief(e.Message));return;
        }
        ZapretPanel.End();
        await SwitchZapret(()=>engines.UseZapret(release,package),$"Версия {release.Tag} установлена. SHA-256 совпал с релизом.",()=>Restore(ZapretPanel,release,asset,"Версия загружена, но пока не включена."));
    }
    void Restore(EnginePanel panel,Release release,ReleaseAsset asset,string message)
    {
        if(lifetime.IsCancellationRequested)return;
        panel.Offer(release,asset,"Повторить "+release.Tag,message);panel.Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty,"Warn");
        ShowTelegram();
    }

    async void ResetZapret(object sender,RoutedEventArgs e)
    {
        if(preview || ZapretPanel.Working || !Confirm($"Вернуть zapret {Zapret.BuiltInVersion} из комплекта Moonlithe? Загруженная версия будет удалена."))return;
        await SwitchZapret(engines.ResetZapret,$"Работает встроенный zapret {Zapret.BuiltInVersion}.",()=>{});
    }

    // The worker keeps one version for its whole life, so active rules are started again.
    async Task SwitchZapret(Action change,string done,Action postponed)
    {
        if(busy)
        {
            postponed();ZapretPanel.Say("Дождись, пока применятся правила, и повтори.","Warn");
            return;
        }
        bool active=session.Active;
        if(active && !Confirm("Чтобы сменить версию zapret, правила нужно перезапустить. Windows снова попросит права администратора. Сделать это сейчас?"))
            {postponed();return;}
        bool lost=false;
        try
        {
            Busy(true);
            if(active)await session.Stop();
            change();
            lost=settings.ForgetMissingStrategies();
            settings.PriorityKey="";settings.PriorityStrategies=[];
            dirty=false;
            Vault.Save(settings,Vault.DefaultPath);
            ZapretPanel.Forget();
            ZapretPanel.Say(done+(lost?" Стратегий, которых в ней нет, больше нет и в правилах: там снова автовыбор.":""),"Mint");
            UpdateDot.Visibility=ShowIf(TelegramPanel.Found!=null && engines.Settings.Telegram.Ready);
        }
        catch(Exception e) when(e is IOException or InvalidDataException or UnauthorizedAccessException){ZapretPanel.Say(Engines.Brief(e.Message),"Warn");}
        finally{Busy(false);}
        ShowEngines();Refresh();
        if(active)await Toggle();
    }

    async Task InstallTelegram()
    {
        if(TelegramPanel.Working || telegramBusy || TelegramPanel.Found is not var (release,asset))return;
        if(!Trusted(release.Link,EngineStore.TelegramSource,"Программа запускается с твоими правами и видит трафик Telegram."))return;
        bool first=!engines.Settings.Telegram.Ready,again=telegram.Running||first;
        try
        {
            var token=TelegramPanel.Begin($"Загружаю {asset.Name}…",true,lifetime.Token);
            ShowTelegram();
            IProgress<double> bar=new Progress<double>(TelegramPanel.Progress);
            await engines.FetchTelegram(release,asset,telegram.Stop,bar.Report,token);
            TelegramPanel.End();TelegramPanel.Forget();
            TelegramPanel.Say($"Версия {release.Tag} установлена. SHA-256 совпал с релизом.","Mint");
            UpdateDot.Visibility=ShowIf(ZapretPanel.Found!=null);
        }
        catch(OperationCanceledException){TelegramPanel.End();Restore(TelegramPanel,release,asset,"Загрузка отменена.");return;}
        catch(Exception e) when(e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            TelegramPanel.End();Restore(TelegramPanel,release,asset,Engines.Brief(e.Message));
            if(!telegram.Running && engines.Settings.TelegramOn)await RunTelegram(true);
            return;
        }
        if(again)await RunTelegram(true);else ShowTelegram();
    }

    async void ToggleTelegram(object sender,RoutedEventArgs e)=>await RunTelegram(TelegramSwitch.IsChecked==true);
    async Task RunTelegram(bool on)
    {
        if(telegramBusy || preview)return;
        telegramBusy=true;telegramError=null;
        engines.Settings.TelegramOn=on;SaveEngines();
        ShowTelegram();
        try
        {
            if(on)await telegram.Start(engines.Settings.Telegram.Sha,lifetime.Token);
            else await telegram.Stop();
        }
        catch(OperationCanceledException){}
        catch(Exception e) when(e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            telegramError=e is Win32Exception?"Windows не дала запустить TG WS Proxy. Проверь антивирус.":Engines.Brief(e.Message);
        }
        finally{telegramBusy=false;}
        if(!lifetime.IsCancellationRequested)ShowTelegram();
    }
    // The program can also be closed from its own tray menu.
    void WatchTelegram()
    {
        if(telegramBusy || telegram.Running==telegramShown)return;
        telegramError=telegramShown && engines.Settings.TelegramOn?"TG WS Proxy закрыт. Включи его снова, если он нужен.":null;
        ShowTelegram();
    }

    void OpenTelegram(object sender,RoutedEventArgs e)
    {
        if(preview || telegram.Read() is not {} address)return;
        try{Process.Start(new ProcessStartInfo(address.Link){UseShellExecute=true})?.Dispose();}
        catch(Win32Exception){Error("Telegram Desktop не найден. Скопируй ссылку и открой её в Telegram.");}
    }
    void CopyTelegram(object sender,RoutedEventArgs e)
    {
        if(preview || telegram.Read() is not {} address)return;
        try{Clipboard.SetText(address.Link);TelegramPanel.Say("Ссылка скопирована. Отправь её себе в «Избранное» и нажми на неё в Telegram.","Mint");}
        catch(ExternalException){Error("Буфер обмена занят другой программой. Повтори попытку.");}
    }
    void UpdateOptionClick(object sender,RoutedEventArgs e)
    {
        engines.Settings.CheckUpdates=UpdateOption.IsChecked==true;
        if(!preview && !SaveEngines())Error("Не удалось сохранить настройку.");
    }
}
