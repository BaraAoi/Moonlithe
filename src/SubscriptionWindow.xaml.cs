using Microsoft.Win32;
using System.Net;
using System.Net.Http;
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
    int?[]? times;

    internal SubscriptionWindow(SubscriptionStore? storage=null,Subscription? sample=null,bool renderOnly=false)
    {
        store=storage??new();
        preview=renderOnly;
        InitializeComponent();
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
            "Изменения сохраняются сразу. Для активных правил нажми «Применить» в основном окне.");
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
        IntroSymbol.Text=warning?"\uE7BA":"\uE774";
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
        Usage.Text=s?.Usage??"VLESS по TCP с REALITY или TLS. Принимаются ссылки, списки Base64 и файлы JSON.";
        Usage.Foreground=Color(s?.Expired==true?"Warn":"Muted");
        Metadata.Visibility=Controls.Visibility=Toolbar.Visibility=Test.Visibility=ShowIf(s!=null);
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
        Metadata.Text=$"Серверов — {s.Nodes.Count}   ·   {s.Updated.ToLocalTime():dd.MM HH:mm}   ·   {state}"+
            (s.SendDeviceId?"   ·   HWID передаётся":s.Source!=null?"   ·   Без HWID":"");
        Use.IsChecked=s.Active;
        AutoUpdate.IsChecked=s.Refresh;
        AutoUpdate.Visibility=Update.Visibility=ShowIf(s.Source!=null);
        AutoUpdate.ToolTip=$"Каждые {s.Interval} ч, пока запущено основное окно Moonlithe.";
        Automatic.Foreground=Color(s.Automatic?"Mint":"Ink");
        Automatic.Content=s.Automatic?"✓  Автовыбор":"Автовыбор";
        DrawRows();
    }

    void DrawRows()
    {
        Rows.Children.Clear();
        if(current is not {} s)return;
        var q=Filter.Text.Trim();
        Hint.Visibility=ShowIf(q=="");
        for(int i=0;i<s.Nodes.Count;i++)
        {
            int index=i;
            var node=s.Nodes[i];
            var (badge,label)=ServerBadge.Create(node.Name,i);
            if(!node.Name.Contains(q,StringComparison.OrdinalIgnoreCase))continue;
            bool selected=!s.Automatic && s.Index==i;
            var line=new DockPanel{Height=48};
            var button=new Button{Content=selected?"✓  Выбран":"Выбрать",MinWidth=100,VerticalAlignment=VerticalAlignment.Center,
                Padding=new Thickness(10,6,10,6),Foreground=Color(selected?"Mint":"Ink"),Background=selected?Ui.Color("#183635"):Ui.Color("#252836")};
            button.Click+=(_,_)=>Change(s with {Index=index,Automatic=false},"Выбран сервер «"+label+"».");
            DockPanel.SetDock(button,Dock.Right);line.Children.Add(button);
            string latency=times==null?"":times[i] is int ms?$"{ms} мс":"нет ответа";
            var delay=new TextBlock{Text=latency,Width=90,FontSize=12,Foreground=Color(times?[i]!=null?"Mint":"Muted")};
            DockPanel.SetDock(delay,Dock.Right);line.Children.Add(delay);
            var protocol=new TextBlock{Text="TCP  ·  "+node.Security,Foreground=Color("Muted"),FontSize=12,Width=126};
            DockPanel.SetDock(protocol,Dock.Right);line.Children.Add(protocol);
            badge.Margin=new Thickness(6,0,14,0);
            line.Children.Add(badge);
            line.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,8,0)});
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
        Summary.IsEnabled=Toolbar.IsEnabled=ListScroll.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=Remove.IsEnabled=false;
        Message(progress);
        var ct=lifetime.Token;
        try{await run(ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(InvalidDataException e){Message(e.Message,true);}
        catch{Message("Не удалось завершить операцию. Проверь файл, доступ к сети и компоненты Moonlithe.",true);}
        finally
        {
            working=false;
            Summary.IsEnabled=Toolbar.IsEnabled=ListScroll.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=Remove.IsEnabled=true;
            if(!ct.IsCancellationRequested)Draw();
        }
    }

    async Task Add(string raw,CancellationToken cancel,bool fromPending=false)
    {
        var text=SubscriptionParser.Clean(raw);
        if((current!=null||unreadable) && !Confirm("Заменить подписку после успешной проверки? Профиль WireGuard останется на диске."))return;
        Subscription next;
        if(SubscriptionParser.IsLink(text))
        {
            var uri=SubscriptionParser.Link(text);
            bool send=SendId.IsChecked==true;
            if(send && !Confirm("Передавать новый идентификатор Moonlithe на "+uri.IdnHost+" при импорте и обновлениях? Это может занять дополнительное место в тарифе. Данные Happ не используются."))return;
            if(!fromPending && HasPending && !Confirm("После успешного импорта убрать ранее сохранённую ссылку?"))return;
            next=await SubscriptionClient.Fetch(text,send,cancel);
        }
        else next=await Task.Run(()=>SubscriptionParser.Parse(text),cancel);
        cancel.ThrowIfCancellationRequested();
        await SubscriptionClient.CheckEngine(next);
        cancel.ThrowIfCancellationRequested();
        times=null;
        expanded=false;
        Filter.Clear();
        Save(next with {Active=true},$"Добавлено серверов — {next.Nodes.Count}."+
            (next.Skipped>0?$" Пропущено записей — {next.Skipped}.":"")+" Подключение можно проверить отдельно.");
        if(fromPending || next.Source!=null)File.Delete(store.Pending);
        SendId.IsChecked=false;
    }

    async void PendingClick(object sender,RoutedEventArgs e)
    {
        await Work("Запрашиваю список по сохранённой ссылке…",ct=>Add(store.PendingUrl(),ct,true));
        PendingCheck.Content="Проверить снова";
    }

    async void ImportClick(object sender,RoutedEventArgs e)
    {
        string raw=Input.Password;
        Input.Clear();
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
            if(SubscriptionParser.IsLink(SubscriptionParser.Clean(text)) && !Confirm("Файл содержит ссылку. Запросить подписку у "+SubscriptionParser.Link(text.Trim()).IdnHost+"?"))return;
            await Add(text,ct);
        });
    }

    async void RefreshClick(object sender,RoutedEventArgs e)
    {
        if(current is not {Source:not null} s)return;
        await Work("Обновляю список, сохраняя выбор сервера…",async ct=>{
            var next=await SubscriptionClient.Update(s,ct);
            ct.ThrowIfCancellationRequested();
            times=null;
            Save(next,"Подписка обновлена. Выбор сохранён.");
        });
    }

    async void MeasureClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        await Work("Измеряю задержку TCP через текущее подключение…",async ct=>{
            times=await Subscription.Measure(s.Nodes,ct);
            var index=Subscription.Fastest(times);
            Message($"Самый быстрый ответ — {s.Nodes[index].Name}, {times[index]} мс. Это время установки TCP-соединения без проверки ключей.");
        });
    }

    async void TestClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        await Work("Проверяю HTTPS через VLESS без изменения системных маршрутов…",async ct=>{
            var node=await s.Choose(ct);
            int port=Engines.FreePort();
            string config=Routing.Build(new Profile{Default=Route.Vpn,Vless=node},0,port);
            try
            {
                using var core=await Engines.StartCore(config);
                using var client=new HttpClient(new SocketsHttpHandler{Proxy=new WebProxy($"socks5://127.0.0.1:{port}"),
                    UseProxy=true,AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(15)};
                using var response=await client.GetAsync("https://www.gstatic.com/generate_204",HttpCompletionOption.ResponseHeadersRead,ct);
                if(response.StatusCode!=HttpStatusCode.NoContent)throw new HttpRequestException();
                Message(node.Name+"   ·   HTTPS через VLESS работает. Системные маршруты не менялись.");
            }
            catch(Exception) when(!ct.IsCancellationRequested)
            {Message("Не удалось получить контрольный ответ через VLESS. Проверь доступность сервера, профиль и срок подписки.",true);}
        });
    }

    void BestClick(object sender,RoutedEventArgs e)
    {
        if(current is {} s)Change(s with {Automatic=true},"При запуске правил Moonlithe выберет сервер с наименьшей задержкой TCP.");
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
        try{File.Delete(store.FileName);current=null;unreadable=false;times=null;Draw();Message("Подписка удалена из Moonlithe.");}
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
    }
    void Search(object sender,TextChangedEventArgs e){if(Rows!=null){DrawRows();ListScroll.ScrollToTop();}}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void DoneClick(object sender,RoutedEventArgs e)=>Close();
    void HandleKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape)Close();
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
        var box=new Border{Width=31,Height=21,CornerRadius=new CornerRadius(4),Background=Ui.Color("#332C4D"),VerticalAlignment=VerticalAlignment.Center};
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
            FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=Ui.Color("#C0ADFF")};
        return (box,name);
    }
}
