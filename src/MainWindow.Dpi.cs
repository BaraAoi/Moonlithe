using System.Windows;
using System.Windows.Controls;

namespace Moonlithe;

public partial class MainWindow
{
    CancellationTokenSource? dpiCancel;
    internal Task ResumeAfterUpgrade()=>Toggle(true,resume:true);

    void RefreshVoice()
    {
        var current=preview?DiscordRtc.Unknown:DiscordRtc.Read();
        VoiceStatus.Foreground=Brush(current.Connected?"Mint":"Warn");
        VoiceStatus.Text=current.Description;
        VoiceInfo.Text=(current.Endpoint==null?"Нет недавнего голосового узла.":$"Последний узел Discord   ·   порт {current.Endpoint.Port}   ·   {current.EndpointAt:HH:mm:ss}")+
            "   ·   По журналу клиента. Ответ шлюза не подтверждает передачу звука.";
        RetryButton.Visibility=ShowIf(session.Active && !dirty && !settings.AlternateDpi && settings.DpiStrategy==Strategies.Auto && session.NativePid>0);
    }

    async void RetryStrategy(object sender,RoutedEventArgs e)
    {
        if(busy || dirty || !session.Healthy || session.NativePid==0 || preview)return;
        var p=settings.Profile(false);
        if(ServiceProbe.ForProfile(p).Length==0){SetNotice("Для подбора выбери Анти-DPI для Discord или YouTube.");return;}
        Busy(true);
        try{notice=await ApplyWithSelection(p,true);}
        catch(Exception ex){notice=Engines.Brief(ex.Message);}
        finally{Busy(false);RefreshVoice();}
    }

    void RefreshStrategy()
    {
        StrategyButton.Content=(settings.DpiStrategy==Strategies.Auto?"Автовыбор":settings.DpiStrategy)+"    ▾";
        StunOption.IsChecked=settings.VoiceStun;
        OriginalOption.IsChecked=settings.OriginalZapret;
        OriginalOption.IsEnabled=StrategyButton.IsEnabled=!settings.AlternateDpi;
        StunOption.IsEnabled=!settings.OriginalZapret && !settings.AlternateDpi;
    }

    void OpenStrategies(object sender,RoutedEventArgs e)
    {
        if(busy)return;
        void Mark(Button button)
        {
            if((string)button.Tag==settings.DpiStrategy)
            {
                button.Background=Brush("Lilac");
                button.Foreground=Brush("Ground");
            }
            else
            {
                button.ClearValue(BackgroundProperty);
                button.ClearValue(ForegroundProperty);
            }
        }
        Mark(AutomaticDpi);
        StrategyList.Children.Clear();
        foreach(string name in Strategies.Names)
        {
            var button=new Button{Content=name,Tag=name,Margin=new Thickness(3),Padding=new Thickness(6,7,6,7)};
            Mark(button);
            button.Click+=PickStrategy;
            StrategyList.Children.Add(button);
        }
        StrategyOverlay.Visibility=Visibility.Visible;
        ShellContent.IsEnabled=false;
        AutomaticDpi.Focus();
    }

    void CloseStrategies(object sender,RoutedEventArgs e)
    {
        StrategyOverlay.Visibility=Visibility.Collapsed;
        ShellContent.IsEnabled=true;
        StrategyButton.Focus();
    }

    void PickStrategy(object sender,RoutedEventArgs e)
    {
        CloseStrategies(sender,e);
        string name=(string)((Button)sender).Tag;
        if(settings.DpiStrategy==name)return;
        settings.DpiStrategy=name;
        Changed();
    }

    void CancelSelection(object sender,RoutedEventArgs e)
    {
        HeroTitle.Text="Останавливаю проверку…";
        dpiCancel?.Cancel();
    }

    internal void SelectionProgress(string name,int done,int total,bool confirm,DpiSample? last)
    {
        if(dpiCancel?.IsCancellationRequested==true)return;
        HeroTitle.Text=confirm?"Проверяю лучшие стратегии…":"Подбираю Анти-DPI…";
        HeroLine.Text=$"{done+1} из {total}   ·   {name}   ·   Esc для отмены";
    }

    internal void ShowSelection(DpiSelection result,bool happ)
    {
        var best=result.Winner;
        StrategyReport.Visibility=Visibility.Visible;
        StrategyWinner.Foreground=Brush(best.Passed==best.Tests.Length?"Mint":"Warn");
        StrategyWinner.Text=(best.Services==0?"Нет подходящей стратегии. Лучший результат   ·   ":"")+best.Summary+"   ·   "+DateTime.Now.ToString("HH:mm:ss");
        StrategyDetails.Text=string.Join("\n",best.Results.Select(r=>r.ToString()))+
            (!best.VoiceTested && best.Tests.Any(t=>t.Discord)?"\n—  Голосовой шлюз не проверен. Зайди в канал и повтори подбор.":"")+
            "\nВремя — среднее по успешным запросам. Передача звука и воспроизведение видео не проверялись."+
            (happ?" При замерах работал туннель Happ.":"");
        static string RowsOf(DpiSample[] results)=>string.Join("\n",results.Select(r=>r.Summary));
        StrategyTable.Text="Повторная проверка\n"+RowsOf(result.Confirmations)+"\n\nПервый проход\n"+RowsOf(result.Trials);
    }

    async Task<string?> ApplyWithSelection(Profile plan,bool retry=false)
    {
        bool discord=plan.Rules.Any(r=>r.Mode==Route.Dpi && r.Domains.Contains("discord.com")
            && r.Apps.Contains("Discord.exe",StringComparer.OrdinalIgnoreCase));
        var tests=ServiceProbe.ForProfile(plan,discord && plan.DpiStrategy==Strategies.Auto && !plan.AlternateDpi?DiscordRtc.Read():null);
        if(session.Active && !retry && session.CurrentStrategy is string active && Strategies.Names.Contains(active))
        {
            if(plan.DpiStrategy==Strategies.Auto)plan.DpiStrategy=active;
            await session.Apply(plan);
            return "Изменения применены. Повторный подбор доступен в разделе «Проверка».";
        }
        if(tests.Length==0)
        {
            if(retry)return "Нет активных доменов Discord или YouTube для подбора.";
            await session.Apply(plan);
            return null;
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        dpiCancel=cancel;
        bool happ=TunnelGuard.HappActive();
        int returnPage=page;
        bool started=retry;
        bool retain=retry || plan.Uses(Route.Vpn);
        string fallback=retry?session.CurrentStrategy??Strategies.Initial:Strategies.Initial;
        try
        {
            StrategyReport.Visibility=Visibility.Collapsed;
            ShowPage(0);
            string key=(happ?"H":"D")+(plan.OriginalZapret?"F":"S")+string.Join(",",tests.Select(t=>t.Format));
            string[] priority=!retry && settings.PriorityKey==key?settings.PriorityStrategies??[]:[];
            async Task Activate(string name)
            {
                if(!started)
                {
                    plan.DpiStrategy=name;
                    await session.Apply(plan);
                    started=true;
                }
                else await session.SwitchStrategy(plan,name);
            }
            HeroTitle.Text="Подбираю Анти-DPI…";
            HeroLine.Text="Подготовка проверки…";
            using var browser=await VoiceCheck.TryCreate(tests,cancel.Token);
            var result=await DpiSelection.Run(tests,Activate,
                (targets,budget,token)=>ServiceProbe.Run(targets,budget,token,browser),SelectionProgress,cancel.Token,priority);
            if(result.Winner.Services>0 && !preview)
            {
                settings.PriorityKey=key;
                settings.PriorityStrategies=result.Preferred;
                try{Vault.Save(settings,Vault.DefaultPath);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            ShowSelection(result,happ);
            var winner=result.Winner;
            if(winner.Services==0 && retain)
            {
                if(session.CurrentStrategy!=fallback)await session.SwitchStrategy(plan,fallback);
                return "Основные адреса не прошли проверку. Сохранены правила с "+fallback+". См. раздел «Проверка».";
            }
            if(winner.Services==0)
                throw new InvalidOperationException("Основные адреса не прошли повторную проверку. Правила выключены. Подробности в разделе «Проверка». Попробуй выбрать стратегию вручную в настройках.");
            return "Анти-DPI   ·   "+winner.Summary+
                (discord && !winner.VoiceTested?"   ·   Голосовой шлюз не проверен.":"")+
                (winner.Passed<tests.Length?"   ·   Часть проверок не прошла. См. «Проверка».":"   ·   Подробнее в разделе «Проверка».")+
                (happ?" При замерах работал Happ.":"");
        }
        catch
        {
            if(started && session.Healthy && retain)
            {
                if(session.CurrentStrategy!=fallback)await session.SwitchStrategy(plan,fallback);
                if(cancel.IsCancellationRequested)return "Подбор остановлен. Сохранены правила с "+fallback+".";
                throw;
            }
            if(started)await session.Stop();
            if(cancel.IsCancellationRequested)return "Подбор отменён. Правила выключены.";
            throw;
        }
        finally
        {
            dpiCancel=null;
            ShowPage(returnPage);
            ShellContent.IsEnabled=true;
        }
    }
}
