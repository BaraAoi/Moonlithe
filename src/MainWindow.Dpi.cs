using System.Windows;
using System.Windows.Controls;

namespace Moonlithe;

public partial class MainWindow
{
    CancellationTokenSource? dpiCancel;

    void RefreshStrategy()
    {
        StrategyButton.Content=(settings.DpiStrategy==Strategies.Auto?"Автовыбор":settings.DpiStrategy)+"    ▾";
        StunOption.IsChecked=settings.VoiceStun;
        StunOption.IsEnabled=StrategyButton.IsEnabled=!settings.AlternateDpi;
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
        DpiCancel.IsEnabled=false;
        DpiTitle.Text="Останавливаю проверку…";
        dpiCancel?.Cancel();
    }

    internal void SelectionProgress(string name,int done,int total,bool confirm,DpiSample? last)
    {
        if(dpiCancel?.IsCancellationRequested==true)return;
        DpiTitle.Text=confirm?"Перепроверяю лучшие стратегии":"Подбираю Анти-DPI";
        DpiCount.Text=$"{done+1} из {total}";
        DpiProgress.Maximum=total;
        DpiProgress.Value=done+1;
        DpiCurrent.Text=name;
        DpiLast.Text=last==null?"Проверяю доступность сервисов…":"Предыдущая   ·   "+last.Summary;
    }

    internal void ShowSelection(DpiSelection result,bool happ)
    {
        var best=result.Winner;
        StrategyReport.Visibility=Visibility.Visible;
        StrategyWinner.Foreground=Brush(best.Passed==best.Tests.Length?"Mint":"Warn");
        StrategyWinner.Text=(best.Services==0?"Нет подходящей стратегии. Лучший результат   ·   ":"")+best.Summary+"   ·   "+DateTime.Now.ToString("HH:mm:ss");
        StrategyDetails.Text=string.Join("\n",best.Results.Select(r=>r.ToString()))+
            "\nВремя указано в среднем по успешным запросам. Голос и воспроизведение видео не проверялись."+
            (happ?" При замерах работал туннель Happ.":"");
        static string RowsOf(DpiSample[] results)=>string.Join("\n",results.Select(r=>r.Summary));
        StrategyTable.Text="Повторная проверка\n"+RowsOf(result.Confirmations)+"\n\nПервый проход\n"+RowsOf(result.Trials);
    }

    async Task<string?> ApplyWithSelection(Profile plan)
    {
        var tests=ServiceProbe.ForProfile(plan);
        if(tests.Length==0)
        {
            await session.Apply(plan);
            return null;
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        dpiCancel=cancel;
        bool happ=TunnelGuard.HappActive();
        bool started=false;
        try
        {
            DpiHint.Text=string.Join(" и ",tests.Select(t=>t.Discord?"Discord":"YouTube").Distinct())+
                "   ·   Сначала доступность, затем время ответа. Проверка может занять больше минуты."+
                (happ?" Включён Happ. Замеры зависят от его туннеля.":"");
            StrategyReport.Visibility=Visibility.Collapsed;
            DpiCancel.IsEnabled=true;
            ShellContent.IsEnabled=false;
            DpiOverlay.Visibility=Visibility.Visible;
            DpiCancel.Focus();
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
            var result=await DpiSelection.Run(tests,Activate,ServiceProbe.Run,SelectionProgress,cancel.Token);
            ShowSelection(result,happ);
            var winner=result.Winner;
            if(winner.Services==0)
                throw new InvalidOperationException("Основные адреса не прошли повторную проверку. Правила выключены. Подробности в разделе «Проверка». Попробуй выбрать стратегию вручную в настройках.");
            return "Анти-DPI   ·   "+winner.Summary+
                (winner.Passed<tests.Length?"   ·   Часть проверок не прошла. См. «Проверка».":"   ·   Подробнее в разделе «Проверка».")+
                (happ?" При замерах работал Happ.":"");
        }
        catch
        {
            if(started)await session.Stop();
            if(cancel.IsCancellationRequested)return "Подбор отменён. Правила выключены.";
            throw;
        }
        finally
        {
            dpiCancel=null;
            DpiOverlay.Visibility=Visibility.Collapsed;
            ShellContent.IsEnabled=true;
        }
    }
}
