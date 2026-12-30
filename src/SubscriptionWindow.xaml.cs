using Microsoft.Win32;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moonlithe;

public partial class SubscriptionWindow : Window
{
    readonly SubscriptionStore store;
    readonly bool preview;
    readonly CancellationTokenSource lifetime=new();
    Subscription? current;
    bool working,expanded,unreadable;
    CancellationTokenSource? pingCancel;
    bool sortByPing=true;
    int completed;
    readonly Dictionary<int,(TextBlock Text,StackPanel Bars)> pingCells=[];

    internal SubscriptionWindow(SubscriptionStore? storage=null,Subscription? sample=null,bool renderOnly=false)
    {
        store=storage??new();
        preview=renderOnly;
        InitializeComponent();Frame.Round(this,(System.Windows.Controls.Border)Content);
        if(!preview)
        {
            Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
        }
        try{current=preview?sample:store.Load();}
        catch{unreadable=true;}
        Closed+=(_,_)=>lifetime.Cancel();
        Draw();
        if(unreadable)Message("Не удалось открыть подписку в этой учётной записи Windows. Можно заменить или удалить её.",true);
        else Message(current==null?"Добавление не изменит маршруты и не отключит работающий VPN.":
            "Пинг измеряется через VLESS. Для изменения работающего подключения нажми «Применить» в основном окне.");
    }

    Brush Color(string key)=>(Brush)FindResource(key);
    static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    bool HasPending=>!preview && File.Exists(store.Pending);
    void Message(string text,bool warning=false)
    {
        Result.Text=text;
        Result.Foreground=Color(warning?"Warn":"Muted");
        if(current!=null)return;
        IntroTitle.Text=warning?"Подписка не добавлена":"Здесь появятся серверы";
        IntroSymbol.Kind=warning?"circle-alert":"globe";
        IntroSymbol.Foreground=Color(warning?"Warn":"Lilac");
        IntroText.Text=warning?text:"После импорта выбери страну или включи автовыбор по задержке.\nПроверка подписки не запускает VPN.";
        if(warning)
        {
            Result.Text=HasPending?"Сохранённая ссылка осталась на этом ПК. Можно повторить запрос или добавить другую.":"Текущее подключение не изменилось.";
            Result.Foreground=Color("Muted");
        }
    }
    void Draw()
    {
        var s=current;
        bool pending=HasPending;
        Guard.Text=!preview && TunnelGuard.HappActive()?"Happ подключён  ·  без переключения":"Без изменения маршрутов";
        TitleText.Text=s?.Title??"Добавить подписку";
        Usage.Text=s?.Usage??"VLESS по TCP с REALITY или TLS, а также gRPC с TLS. Принимаются ссылки, списки Base64 и файлы JSON.";
        Usage.Foreground=Color(s?.Expired==true?"Warn":"Muted");
        Metadata.Visibility=Controls.Visibility=Toolbar.Visibility=Test.Visibility=ShowIf(s!=null);
        PingHeader.Visibility=ShowIf(s!=null);
        Remove.Visibility=ShowIf(s!=null||unreadable);
        Intro.Visibility=ShowIf(s==null);
        ListScroll.Visibility=ShowIf(s!=null);
        ImportPanel.Visibility=ShowIf(s==null||expanded||pending);
        Replace.Visibility=ShowIf(!pending);
        Replace.Content=expanded?"Свернуть":"Заменить";
        PendingRow.Visibility=ShowIf(pending);
        if(pending)
        {
            try{PendingInfo.Text=SubscriptionParser.Link(store.PendingUrl()).IdnHost+"   ·   Ссылка скрыта";}
            catch{PendingInfo.Text="Ссылка недоступна в этой учётной записи Windows";}
        }
        Selection.Text=pending && s==null?"Ссылка сохранена":s==null?"Профиль не добавлен":"VPN   ·   "+(s.Active?s.Choice:"подписка выключена");
        if(s==null){Rows.Children.Clear();return;}
        string state=s.DeviceLimit?"Лимит устройств включён":s.Source!=null?"Лимит устройств неизвестен":"Из файла или ключа";
        int grpc=s.Nodes.Count(n=>n.GrpcService!=null);
        Metadata.Text=$"TCP {s.Nodes.Count-grpc}  ·  gRPC {grpc}  ·  {s.Updated.ToLocalTime():dd.MM HH:mm}  ·  {state}"+
            (s.SendDeviceId?"   ·   HWID передаётся":s.Source!=null?"   ·   Без HWID":"");
        Use.IsChecked=s.Active;
        AutoUpdate.IsChecked=s.Refresh;
        AutoUpdate.Visibility=Update.Visibility=ShowIf(s.Source!=null);
        AutoUpdate.ToolTip=$"Каждые {s.Interval} ч, пока запущено основное окно Moonlithe.";
        Automatic.Foreground=Color(s.Automatic?"Mint":"Ink");
        Automatic.Background=Color(s.Automatic?"MintTint":"Raised");
        Automatic.Content=s.Automatic?"✓  Автовыбор":"Автовыбор";
        Automatic.ToolTip=s.Automatic?"Вернуться к ручному выбору сервера":"Использовать сервер с наименьшим пингом среди ответивших";
        DrawPingHeader(s);
        DrawRows();
    }

    void DrawPingHeader(Subscription s)
    {
        var ping=s.Ping;
        bool running=pingCancel!=null;
        StopPing.Visibility=ShowIf(running);
        PingSort.Visibility=ShowIf(!running && ping!=null);
        PingSort.Content=sortByPing?"Пинг  ↑":"По списку";
        PingScale.ScaleX=running?(double)completed/s.Nodes.Count:0;
        PingSummary.Foreground=Color(running?"Lilac":ping?.Best!=null?"Mint":ping!=null?"Warn":"Muted");
        if(running)
        {
            PingSummary.Text="Измеряю пинг через VLESS…";
            PingCount.Text=$"Проверено {completed} из {s.Nodes.Count}";
        }
        else if(ping==null)
        {
            PingSummary.Text="Нажми «Тест пинга», чтобы сравнить серверы";
            PingCount.Text=$"Серверов — {s.Nodes.Count}";
        }
        else
        {
            PingSummary.Text=ping.Best is int best?$"Лучший пинг   ·   {ping.Ms[best]} мс   ·   {s.Nodes[best].Caption}":"Нет ответов HTTPS";
            var when=ping.Checked.ToLocalTime();
            var stamp=when.Date==DateTime.Today?when.ToString("HH:mm"):when.ToString("dd.MM HH:mm");
            PingCount.Text=$"Ответили {ping.Successes}/{s.Nodes.Count}  ·  {stamp}"+(ping.ViaHapp?"  ·  Happ":"");
        }
        PingSummary.ToolTip=PingSummary.Text;
    }

    void ShowLatency(int index,int? ms,bool pending=false)
    {
        if(!pingCells.TryGetValue(index,out var cell))return;
        int bars=ms switch {null=>0,<=80=>4,<=160=>3,<=300=>2,_=>1};
        var color=ms==null?Color("Muted"):bars>=3?Color("Mint"):bars==2?Color("Warn"):Color("Danger");
        cell.Text.Text=pending?pingCancel!=null?"…":"—":ms!=null?$"{ms} мс":"Нет ответа";
        cell.Text.Foreground=color;
        cell.Text.ToolTip=pending?"Ожидает проверки":ms!=null?"Медиана трёх запросов HTTPS через этот сервер":"Не получены три ответа HTTPS";
        for(int i=0;i<4;i++)((Border)cell.Bars.Children[i]).Background=i<bars?color:Ui.Color("#4E4D51");
    }

    void DrawRows()
    {
        Rows.Children.Clear();
        pingCells.Clear();
        if(current is not {} s)return;
        var q=Filter.Text.Trim();
        Hint.Visibility=ShowIf(q=="");
        var ping=s.Ping;
        var order=sortByPing && ping!=null?ping.Order():Enumerable.Range(0,s.Nodes.Count);
        int? best=ping?.Best;
        foreach(int i in order)
        {
            int index=i;
            var node=s.Nodes[i];
            var (badge,label)=ServerBadge.Create(node.Name,i);
            if(!(node.Name+" "+node.Transport+" "+node.Security).Contains(q,StringComparison.OrdinalIgnoreCase))continue;
            bool selected=s.Automatic?best==i:s.Index==i;
            var line=new DockPanel{Height=46};
            var button=new Button{Content=selected?s.Automatic?"✓  Авто":"✓  Выбран":"Выбрать",MinWidth=100,VerticalAlignment=VerticalAlignment.Center,
                Padding=new Thickness(10,0,10,0),Foreground=Color(selected?"Mint":"Ink"),Background=Color(selected?"MintTint":"Raised"),MinHeight=32};
            button.ToolTip="Выбрать вручную";
            button.Click+=(_,_)=>Change(s with {Index=index,Automatic=false},"Выбран сервер «"+label+"».");
            DockPanel.SetDock(button,Dock.Right);line.Children.Add(button);
            var delay=new StackPanel{Width=120,Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var bars=new StackPanel{Orientation=Orientation.Horizontal,Height=15,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0)};
            for(int j=0;j<4;j++)bars.Children.Add(new Border{Width=3,Height=5+3*j,CornerRadius=new CornerRadius(1),
                VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,2,0)});
            var time=new TextBlock{FontSize=13,FontWeight=FontWeights.SemiBold};
            delay.Children.Add(bars);delay.Children.Add(time);
            pingCells.Add(index,(time,bars));
            ShowLatency(i,ping?.Ms[i],ping==null||pingCancel!=null);
            DockPanel.SetDock(delay,Dock.Right);line.Children.Add(delay);
            var protocol=new TextBlock{Text=node.Transport+"  ·  "+node.Security,Foreground=Color("Muted"),FontSize=12,Width=114};
            DockPanel.SetDock(protocol,Dock.Right);line.Children.Add(protocol);
            badge.Margin=new Thickness(6,0,14,0);
            line.Children.Add(badge);
            line.Children.Add(new TextBlock{Text=label,ToolTip=label,Foreground=Color(i==best?"Mint":"Ink"),
                FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,8,0)});
            Rows.Children.Add(new Border{Child=line,BorderBrush=Color("Rim"),BorderThickness=new Thickness(0,Rows.Children.Count==0?0:1,0,0)});
        }
        if(Rows.Children.Count==0)Rows.Children.Add(new TextBlock{Text="Серверы не найдены",Margin=new Thickness(12,18,0,0),Foreground=Color("Muted")});
    }

    void Save(Subscription next,string message)
    {
        if(!preview)store.Save(next);
        current=next;
        unreadable=false;
        Draw();
        Message(message);
    }
    void Change(Subscription next,string message)
    {
        try{Save(next,message);}
        catch{Draw();Message("Изменения не сохранены. Проверь доступ к папке приложения.",true);}
    }

    bool Confirm(string question)=>MessageBox.Show(this,question,"Moonlithe",MessageBoxButton.YesNo,
        MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;

    async Task Work(string progress,Func<CancellationToken,Task> run)
    {
        if(working||preview)return;
        working=true;
        Summary.IsEnabled=Toolbar.IsEnabled=ListScroll.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=Remove.IsEnabled=PingSort.IsEnabled=false;
        Message(progress);
        var ct=lifetime.Token;
        try{await run(ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(InvalidDataException e){Message(e.Message,true);}
        catch{Message("Не удалось завершить операцию. Проверь файл, доступ к сети и компоненты Moonlithe.",true);}
        finally
        {
            working=false;
            Summary.IsEnabled=Toolbar.IsEnabled=ListScroll.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=Remove.IsEnabled=PingSort.IsEnabled=true;
            if(!ct.IsCancellationRequested)Draw();
        }
    }

    async Task Add(string raw,CancellationToken cancel,bool fromPending=false)
    {
        var text=SubscriptionParser.Clean(raw);
        if((current!=null||unreadable) && !Confirm("Заменить подписку после успешной проверки? Профиль WireGuard останется на диске."))
        {Message("Замена отменена.");return;}
        Subscription next;
        if(SubscriptionParser.IsLink(text))
        {
            var uri=SubscriptionParser.Link(text);
            bool send=SendId.IsChecked==true;
            if(send && !Confirm("Передавать новый идентификатор Moonlithe на "+uri.IdnHost+" при импорте и обновлениях? Это может занять дополнительное место в тарифе. Данные Happ не используются."))
            {Message("Импорт отменён. HWID не передавался.");return;}
            if(!fromPending && HasPending && !Confirm("После успешного импорта убрать ранее сохранённую ссылку?"))
            {Message("Импорт отменён. Сохранённая ссылка не менялась.");return;}
            next=await SubscriptionClient.Fetch(text,send,cancel);
        }
        else next=await Task.Run(()=>SubscriptionParser.Parse(text),cancel);
        cancel.ThrowIfCancellationRequested();
        await SubscriptionClient.CheckEngine(next);
        cancel.ThrowIfCancellationRequested();
        expanded=false;
        Filter.Clear();
        Save(next with {Active=true},$"Добавлено серверов — {next.Nodes.Count}."+
            (next.Skipped>0?$" Пропущено записей — {next.Skipped}.":"")+" Подключение можно проверить отдельно.");
        if(fromPending || next.Source!=null)File.Delete(store.Pending);
        SendId.IsChecked=false;
        Input.Clear();
    }

    async void PendingClick(object sender,RoutedEventArgs e)
    {
        using var entry=Input.SecurePassword;
        if(entry.Length!=0){ImportClick(sender,e);return;}
        await Work("Запрашиваю список по сохранённой ссылке…",ct=>Add(store.PendingUrl(),ct,true));
        PendingCheck.Content="Повторить для сохранённой";
    }

    async void ImportClick(object sender,RoutedEventArgs e)
    {
        string raw=Input.Password;
        await Work("Проверяю подписку…",ct=>Add(raw,ct));
    }

    async void FromFile(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Title="Добавить подписку",Filter="Подписка VLESS|*.txt;*.json;*.conf|Все файлы|*.*"};
        if(dlg.ShowDialog(this)!=true)return;
        await Work("Проверяю файл…",async ct=>{
            if(new FileInfo(dlg.FileName).Length>SubscriptionParser.MaxBytes)
                throw new InvalidDataException("Предел размера файла — 2 МБ.");
            var text=await File.ReadAllTextAsync(dlg.FileName,new UTF8Encoding(false,true),ct);
            if(SubscriptionParser.IsLink(SubscriptionParser.Clean(text)) && !Confirm("Файл содержит ссылку. Запросить подписку у "+SubscriptionParser.Link(text.Trim()).IdnHost+"?"))
            {Message("Импорт отменён.");return;}
            await Add(text,ct);
        });
    }

    async void RefreshClick(object sender,RoutedEventArgs e)
    {
        if(current is not {Source:not null} s)return;
        await Work("Обновляю список, сохраняя выбор сервера…",async ct=>{
            var next=await SubscriptionClient.Update(s,ct);
            ct.ThrowIfCancellationRequested();
            Save(next,$"Серверов — {next.Nodes.Count}. Пропущено записей — {next.Skipped}. Выбор сохранён.");
        });
    }

    void SortClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s||working)return;
        sortByPing=!sortByPing;
        DrawPingHeader(s);
        DrawRows();
        ListScroll.ScrollToTop();
    }
    void CancelPing(object sender,RoutedEventArgs e)=>pingCancel?.Cancel();

    async Task<Subscription?> Measure(Subscription s,CancellationToken cancel,bool automatic=false)
    {
        using var source=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        pingCancel=source;
        completed=0;
        DrawPingHeader(s);
        DrawRows();
        if(automatic && PingTest.Priority(s,TunnelGuard.HappActive()).Length>0)PingCount.Text="Проверяю лучшие серверы…";
        Message(automatic && PingTest.Priority(s,TunnelGuard.HappActive()).Length>0?"Проверяю приоритетные серверы…":"Проверяю все серверы подписки. Результат — медиана трёх HTTPS-запросов через каждый сервер.");
        try
        {
            var progress=new Progress<PingResult>(result=>{
                if(pingCancel!=source||source.IsCancellationRequested)return;
                completed++;
                ShowLatency(result.Index,result.Milliseconds);
                DrawPingHeader(s);
            });
            var report=await PingTest.Run(s,progress,source.Token,automatic,()=>Message("Проверяю весь список…"));
            source.Token.ThrowIfCancellationRequested();
            pingCancel=null;
            var next=s.WithPing(report);
            string message=report.Best==null?PingTest.NoAnswer:
                s.Automatic?"Автовыбор   ·   "+next.Selected.Caption+"   ·   "+report.Ms[next.Index]+" мс. Действующие правила можно обновить кнопкой «Применить».":
                "Выбор вручную сохранён. Нажми «Автовыбор», чтобы использовать самый быстрый доступный сервер.";
            sortByPing=true;
            Save(next,message);
            if(report.Best==null)Message(message,true);
            ListScroll.ScrollToTop();
            return next;
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        {
            Message("Тест отменён. Предыдущий выбор и результаты сохранены.");
            return null;
        }
        finally{pingCancel=null;}
    }

    async void MeasureClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        await Work("Измеряю пинг…",ct=>Measure(s,ct));
    }

    async void TestClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        await Work("Проверяю HTTPS через VLESS без изменения системных маршрутов…",async ct=>{
            if(s.NeedsPing(TunnelGuard.HappActive()))
            {
                if(await Measure(s,ct,true) is not {} next)return;
                s=next;
            }
            var node=s.Choose();
            Message("Проверяю HTTPS   ·   "+node.Caption);
            var result=await VlessCheck.Run(node,ct);
            ct.ThrowIfCancellationRequested();
            var context=TunnelGuard.HappActive()?" Тест проходил через действующий Happ.":"";
            Message(node.Caption+"   ·   "+result.Detail+context,!result.Success);
            if(result.Success)Result.Foreground=Color("Mint");
        });
    }

    async void BestClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s||working)return;
        if(s.Automatic)
        {
            Change(s with {Automatic=false},"Ручной выбор   ·   "+s.Selected.Caption);
            return;
        }
        Filter.Clear();
        sortByPing=true;
        var auto=s with {Automatic=true};
        if(!preview && auto.NeedsPing(TunnelGuard.HappActive()))
            await Work("Выбираю сервер по пингу…",ct=>Measure(auto,ct,true));
        else
        {
            if(auto.Ping is {} ping)auto=auto.WithPing(ping);
            Change(auto,auto.Choice+". Для работающих правил нажми «Применить» в основном окне.");
            ListScroll.ScrollToTop();
        }
    }
    void UseClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        bool use=Use.IsChecked==true;
        Change(s with {Active=use},use?"Для правил VPN выбрана подписка.":"Для VPN доступен WireGuard. Без него трафик VPN будет заблокирован при включении правил.");
    }
    void AutoClick(object sender,RoutedEventArgs e)
    {
        if(current is {} s)Change(s with {Refresh=AutoUpdate.IsChecked==true},"Настройки обновления сохранены.");
    }
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(preview||!Confirm("Удалить подписку из Moonlithe? При следующем применении правил будет использоваться WireGuard, если он добавлен."))return;
        try{File.Delete(store.FileName);current=null;unreadable=false;Draw();Message("Подписка удалена из Moonlithe.");}
        catch{Message("Не удалось удалить подписку.",true);}
    }
    void DropPending(object sender,RoutedEventArgs e)
    {
        if(preview||!Confirm("Удалить сохранённую ссылку из Moonlithe?"))return;
        try{File.Delete(store.Pending);Draw();Message("Ссылка удалена.");}catch{Message("Не удалось удалить ссылку.",true);}
    }
    void Expand(object sender,RoutedEventArgs e){expanded=!expanded;SendId.IsChecked=false;Input.Clear();Draw();}
    void InputChanged(object sender,RoutedEventArgs e)
    {
        using var value=Input.SecurePassword;
        if(InputHint!=null)InputHint.Visibility=ShowIf(value.Length==0);
        PendingCheck.IsEnabled=value.Length==0;
        PendingRow.Opacity=value.Length==0?1:0.6;
        ImportButton.Content=value.Length==0?"Добавить":"Добавить введённую";
    }
    void Search(object sender,TextChangedEventArgs e){if(Rows!=null){DrawRows();ListScroll.ScrollToTop();}}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void DoneClick(object sender,RoutedEventArgs e)=>Close();
    void HandleKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){if(pingCancel!=null)pingCancel.Cancel();else Close();}
        if(e.Key==Key.Enter && Input.IsKeyboardFocused && !working)ImportClick(this,e);
    }
}

// Regional indicators are separate glyphs on many Windows versions.
internal static class ServerBadge
{
    static readonly (string Code,string Words,string Colors)[] Flags=[
        ("SE","Швеция|Sweden",""),("FI","Финляндия|Finland",""),("NO","Норвегия|Norway",""),
        ("DE","Германия|Germany","222431 DE3E42 F6C641"),("BG","Болгария|Bulgaria","FFFFFF 27996E D64241"),
        ("NL","Нидерланды|Голландия|Netherlands","CB4045 FFFFFF 375BA7"),("PL","Польша|Poland","FFFFFF E6395D"),
        ("FR","Франция|France","|3055A6 FFFFFF E9424C"),("IT","Италия|Italy","|20986B FFFFFF E9424C"),
        ("BE","Бельгия|Belgium","|1C1D22 FFDC4E F4484A"),("IE","Ирландия|Ireland","|31A77C FFFFFF FF9343"),
        ("AT","Австрия|Austria","EB3E55 FFFFFF EB3E55"),("EE","Эстония|Estonia","4692EA 1B1C24 FFFFFF"),
        ("RU","Россия|Russia","FFFFFF 365EBC D44446"),("LT","Литва|Lithuania","FFC740 137565 C44649"),
        ("RO","Румыния|Romania","|27469F FFD440 DE3F47"),("UA","Украина|Ukraine","256FCD FFDF36"),
        ("GB","Британия|Kingdom",""),("CA","Канада|Canada",""),("US","США|United States","")];
    internal static (FrameworkElement Element,string Name) Create(string name,int index)
    {
        var match=Regex.Match(name,@"(?:\ud83c[\udde6-\uddff]){2}");
        string iso=match.Success?new string([(char)('A'+match.Value[1]-0xdde6),(char)('A'+match.Value[3]-0xdde6)]):"";
        var info=Flags.FirstOrDefault(x=>iso!=""?x.Code==iso:x.Words.Split('|').Any(w=>name.Contains(w,StringComparison.OrdinalIgnoreCase)));
        if(iso=="")iso=info.Code??"";
        if(match.Success && name.Length>match.Length)name=name.Replace(match.Value,"").Trim();
        var box=new Border{Width=31,Height=21,CornerRadius=new CornerRadius(4),Background=Ui.Color("#3B375B"),VerticalAlignment=VerticalAlignment.Center};
        var c=new Canvas{Width=31,Height=21,Clip=new RectangleGeometry(new Rect(0,0,31,21),4,4)};
        void Area(double x,double y,double width,double height,string hex)
        {
            var rect=new System.Windows.Shapes.Rectangle{Width=width,Height=height,Fill=Ui.Color("#"+hex)};
            Canvas.SetLeft(rect,x);Canvas.SetTop(rect,y);c.Children.Add(rect);
        }
        if(!string.IsNullOrEmpty(info.Colors))
        {
            var vertical=info.Colors.StartsWith('|');
            string[] colors=info.Colors.TrimStart('|').Split(' ');
            double d=(vertical?31d:21d)/colors.Length;
            for(int i=0;i<colors.Length;i++)
                if(vertical)Area(i*d,0,d+1,21,colors[i]);else Area(0,i*d,31,d+1,colors[i]);
        }
        else if(iso is "SE" or "FI" or "NO")
        {
            Area(0,0,31,21,iso=="SE"?"1B6AB1":iso=="FI"?"FFFFFF":"CC3147");
            var cross=iso=="SE"?"FFDA31":iso=="FI"?"285698":"FFFFFF";
            Area(8,0,4,21,cross);Area(0,8,31,4,cross);
            if(iso=="NO"){Area(9,0,2,21,"17356E");Area(0,9,31,2,"17356E");}
        }
        if(c.Children.Count!=0)box.Child=c;
        else box.Child=new TextBlock{Text=iso!=""?iso:(index+1).ToString("00"),HorizontalAlignment=HorizontalAlignment.Center,
            FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=Ui.Color("#CFC8FF")};
        return (box,name);
    }
}
