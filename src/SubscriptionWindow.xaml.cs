using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Moonlithe;

public partial class SubscriptionWindow : Window
{
    readonly SubscriptionStore store;
    readonly bool preview;
    readonly CancellationTokenSource lifetime=new();
    Subscription? current;
    bool working,expanded,unreadable;
    CancellationTokenSource? pingCancel;
    // Results of the running test. Unfinished servers have no entry.
    Dictionary<int,int?>? live;
    // The country whose servers are on the right. Empty means all of them.
    string view="";
    string? emblem;
    bool blocked;
    readonly Dictionary<string,PlaceTile> countryTiles=[],serverTiles=[];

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
        Map.Chosen+=code=>{PickCountry(code);CountryList.Item(code)?.BringIntoView();};
        Map.Opening+=()=>OpenMap(true);
        BigBolt.Child=PlaceTile.Bolt(54);
        view=Home();
        Draw();
        Loaded+=async (_,_)=>{if(current is {Ping:null} s && !unreadable)await Work("Измеряю пинг…",ct=>Measure(s,ct),true);};
        if(unreadable)Message("Не удалось открыть подписку в этой учётной записи Windows. Можно заменить или удалить её.",true);
        else Message(current==null?"Добавление не изменит маршруты и не отключит работающий VPN.":
            "Выбери страну: Moonlithe возьмёт самый быстрый её сервер. Работающее подключение изменится после «Применить» в основном окне.");
    }

    Brush Color(string key)=>(Brush)FindResource(key);
    static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    bool HasPending=>!preview && File.Exists(store.Pending);
    void Message(string text,bool warning=false)
    {
        Result.Text=text;
        Result.Foreground=Color(warning?"Warn":"Muted");
        if(current!=null)return;
        IntroTitle.Text=warning?"Подписка не добавлена":"Подойдёт почти любая ссылка";
        IntroSymbol.Kind=warning?"circle-alert":"globe";
        IntroSymbol.Foreground=Color(warning?"Warn":"Lilac");
        IntroText.Text=warning?text:"VLESS, VMess, Trojan, Shadowsocks, Hysteria, TUIC, AnyTLS, WireGuard, SOCKS5 и HTTP. Списки Base64, Clash, sing-box и Xray, ключи Amnezia, а также ссылки «Открыть в приложении».";
        if(warning)
        {
            Result.Text=HasPending?"Сохранённая ссылка осталась на этом ПК. Можно повторить запрос или добавить другую.":"Текущее подключение не изменилось.";
            Result.Foreground=Color("Muted");
        }
    }
    // The highlighted country: the chosen one, or the one where the chosen server is.
    string Home()=>current is not {} s?"":s.Automatic?s.Area:Countries.Of(s.Selected).Code;
    int? Ms(int i)=>live!=null?live.GetValueOrDefault(i):current?.Ping?.Ms[i];
    bool Waiting(int i)=>live!=null?!live.ContainsKey(i):current?.Ping==null;
    // The server that is or will be used, as far as it is known.
    int? Chosen(Subscription s)=>!s.Automatic?s.Index:Best(Enumerable.Range(0,s.Nodes.Count).Where(s.Allowed));
    int? Best(IEnumerable<int> nodes)=>nodes.Where(i=>Ms(i)>0).OrderBy(i=>current!.Nodes[i].Weak).ThenBy(i=>Ms(i)).Select(i=>(int?)i).FirstOrDefault();

    void Draw()
    {
        var s=current;
        bool pending=HasPending;
        Guard.Text=!preview && TunnelGuard.HappActive()?"Happ подключён, его соединение не изменится":"";
        Controls.Visibility=Toolbar.Visibility=Test.Visibility=Lists.Visibility=Quota.Visibility=MapButton.Visibility=ShowIf(s!=null);
        Map.IsHitTestVisible=s!=null;
        if(s==null)OpenMap(false);
        // An unreadable subscription can only be removed or replaced.
        if(unreadable)Toolbar.Visibility=Visibility.Visible;
        FilterBox.Visibility=PingButton.Visibility=ShowIf(s!=null);
        Intro.Visibility=ShowIf(s==null);
        ImportPanel.Visibility=ShowIf(s==null||expanded||pending);
        Replace.Visibility=ShowIf(!pending && s!=null);
        Replace.Content=expanded?"Свернуть":"Заменить";
        PendingRow.Visibility=ShowIf(pending);
        if(pending)
        {
            try{PendingInfo.Text=SubscriptionParser.Link(store.PendingUrl()).IdnHost+"   ·   Ссылка скрыта";}
            catch{PendingInfo.Text="Ссылка недоступна в этой учётной записи Windows";}
        }
        Update.Visibility=AutoUpdate.Visibility=ShowIf(s?.Source!=null);
        Traffic.Visibility=ShowIf(s?.Total>0);
        if(s==null)
        {
            TitleText.Text="";TitleInfo.Text="";Nothing.Visibility=Visibility.Collapsed;
            DrawHero(IsLoaded);
            return;
        }
        string state=s.DeviceLimit?"Лимит устройств включён":s.Source!=null?"Лимит устройств неизвестен":"Из файла или ключа";
        TitleText.Text=s.Title;
        TitleInfo.Text=Ui.Count(s.Nodes.Count,"сервер","сервера","серверов")+$", обновлено {s.Updated.ToLocalTime():dd.MM в HH:mm}";
        Head.ToolTip=state+(s.SendDeviceId?"\nHWID передаётся":s.Source!=null?"\nБез HWID":"");
        Usage.Text=s.Traffic!=""?s.Traffic:s.Term!=""?s.Term:s.Usage;
        Term.Text=s.Traffic!=""?s.Term:"";
        Usage.Foreground=Color(s.Expired && s.Traffic==""?"Warn":"Muted");Term.Foreground=Color(s.Expired?"Warn":"Muted");
        if(s.Total is >0 and var total)
        {
            double part=Math.Clamp((double)((s.Download??0)+(s.Upload??0))/total,0,1);
            TrafficFill.Width=Math.Max(part>0?4:0,Quota.Width*part);
            TrafficFill.Background=Color(part>.95?"Danger":part>.8?"Warn":"Mark");
        }
        Use.IsChecked=s.Active;
        AutoUpdate.IsChecked=s.Refresh;
        AutoUpdate.ToolTip=$"Каждые {s.Interval} ч, пока запущено основное окно Moonlithe.";
        DrawLists();
    }

    // Called for every new result of the test, so it changes the tiles in place.
    void DrawLists()
    {
        if(current is not {} s)return;
        string q=Filter.Text.Trim();
        Hint.Visibility=ShowIf(q=="");
        bool Found(int i)
        {
            var n=s.Nodes[i];
            return (n.Name+" "+Countries.Of(n).Name+" "+n.Protocol+" "+n.Transport+" "+n.Security).Contains(q,StringComparison.OrdinalIgnoreCase);
        }
        var all=Enumerable.Range(0,s.Nodes.Count).ToArray();
        var groups=all.GroupBy(i=>Countries.Of(s.Nodes[i])).Select(g=>(Country:g.Key,Nodes:g.ToArray(),Best:Best(g))).ToList();
        // While the test runs the tiles stay where they are.
        var place=CountryList.Keys.Select((key,i)=>(key,i)).ToDictionary(x=>x.key,x=>x.i);
        var sorted=live!=null && groups.All(g=>place.ContainsKey(g.Country.Code))?groups.OrderBy(g=>place[g.Country.Code]):
            groups.OrderBy(g=>g.Country==Countries.Unknown).ThenBy(g=>g.Best is int i?Ms(i):int.MaxValue).ThenBy(g=>g.Nodes[0]);

        PlaceTile Get(Dictionary<string,PlaceTile> tiles,string key,Func<PlaceTile> make)=>tiles.TryGetValue(key,out var tile)?tile:tiles[key]=make();
        var countries=new List<(string,FrameworkElement)>();
        if(q=="")
        {
            var auto=Get(countryTiles,"",()=>{var t=new PlaceTile(PlaceTile.Bolt(34),false);t.Click+=(_,_)=>PickCountry("");return t;});
            int? best=Best(all);
            auto.Show("Автовыбор",best is int i?"Самый быстрый сервер  ·  "+Countries.Of(s.Nodes[i]).Name:"Самый быстрый сервер из всех стран",best is int b?Ms(b):null,all.Any(Waiting));
            countries.Add(("",auto));
        }
        foreach(var (country,nodes,best) in sorted)
        {
            if(q!="" && !nodes.Any(Found))continue;
            var tile=Get(countryTiles,country.Code,()=>{var t=new PlaceTile(new Flag{Code=country.Code,Width=34,Height=34},false);t.Click+=(_,_)=>PickCountry(country.Code);return t;});
            tile.Show(country.Name,Ui.Count(nodes.Length,"сервер","сервера","серверов"),best is int i?Ms(i):null,best==null && nodes.Any(Waiting));
            countries.Add((country.Code,tile));
        }
        CountryList.Show(countries,Home());

        var order=ServerList.Keys.Select((key,i)=>(key,i)).ToDictionary(x=>x.key,x=>x.i);
        bool search=q!="";
        var shown=all.Where(i=>search?Found(i):view=="" || Countries.Of(s.Nodes[i]).Code==view);
        shown=live!=null && shown.All(i=>order.ContainsKey(i.ToString()))?shown.OrderBy(i=>order[i.ToString()]):shown.OrderBy(i=>Ms(i) is >0 and int ms?ms:int.MaxValue);
        var servers=new List<(string,FrameworkElement)>();
        if(!search)
        {
            var fastest=Get(serverTiles,"",()=>{var t=new PlaceTile(PlaceTile.Bolt(26),true);t.Click+=(_,_)=>PickCountry(view);return t;});
            int? best=Best(shown);
            fastest.Show("Самый быстрый",best is int i?s.Nodes[i].Caption:"Определит пинг",best is int b?Ms(b):null,shown.Any(Waiting));
            servers.Add(("",fastest));
        }
        foreach(int i in shown)
        {
            int index=i;var node=s.Nodes[i];
            var tile=Get(serverTiles,i.ToString(),()=>{var t=new PlaceTile(null,true);t.Click+=(_,_)=>PickServer(index);return t;});
            tile.Show(node.Caption,node.Protocol+"  ·  "+node.Transport+(node.Security=="VLESS Encryption"?"  ·  Encryption":"  ·  "+node.Security),Ms(i),Waiting(i),node.Warning);
            servers.Add((i.ToString(),tile));
        }
        ServerList.Show(servers,s.Automatic?view==s.Area?"":null:s.Index.ToString());
        int count=servers.Count-(search?0:1);
        ListTitle.Text=search?"Найденные серверы":view==""?"Все серверы":Countries.Get(view).Name;
        ListCount.Text=Ui.Count(count,"сервер","сервера","серверов");
        Lists.Visibility=ShowIf(count>0);Nothing.Visibility=ShowIf(count==0);
        Map.Progress=live!=null?Math.Max(.01,(double)live.Count/s.Nodes.Count):0;
        PingButton.Content=live!=null?$"Стоп   {live.Count} из {s.Nodes.Count}":"Проверить пинг";
        Ui.Icon(PingButton,live!=null?"x":"activity");
        DrawHero(IsLoaded);
    }

    void DrawHero(bool animate)
    {
        var s=current;
        int? chosen=s==null?null:Chosen(s);
        bool world=s==null || s.Automatic && s.Area=="";
        var country=chosen is int i?Countries.Of(s!.Nodes[i]):s!=null && s.Area!=""?Countries.Get(s.Area):Countries.Unknown;
        string sign=s==null?"new":s.Automatic && s.Area=="" && chosen==null?"auto":country.Code;
        PlaceText.Text=s==null?"Добавить подписку":sign=="auto"?"Автовыбор":country.Name;
        FitName();
        Selection.Text=s==null?"Вставь ссылку ниже. Работающий VPN не отключится.":!s.Active?"Подписка выключена":
            chosen is int c?(s.Automatic?"Самый быстрый: ":"Выбран вручную: ")+s.Nodes[c].Caption:live!=null?"Ищу самый быстрый сервер…":"Самый быстрый сервер определит пинг";
        int? ms=chosen is int m?Ms(m):null;
        Speed.Visibility=ShowIf(s!=null);Selection.MaxWidth=s!=null?300:400;
        BigSignal.Show(ms,ms==null);
        BigTime.Text=ms!=null?ms+" мс":live!=null?"Измеряю…":s?.Ping!=null?"Нет ответа":"Пинг не измерен";
        BigTime.Foreground=Color(Signal.Tone(ms));

        if(emblem!=sign)
        {
            bool first=emblem==null;emblem=sign;
            bool bolt=sign is "auto";
            BigBolt.Visibility=ShowIf(bolt);BigFlag.Visibility=ShowIf(!bolt);BigFlag.Code=sign;
            if(!first && animate && Motion.On)
            {
                foreach(var axis in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})
                    EmblemScale.BeginAnimation(axis,new DoubleAnimation(.78,1,TimeSpan.FromMilliseconds(420)){EasingFunction=Motion.Spring});
                Now.BeginAnimation(OpacityProperty,new DoubleAnimation(.5,1,TimeSpan.FromMilliseconds(220)));
            }
        }
        Map.Show(s==null?[]:Places(s,Ms,Waiting),country==Countries.Unknown?"":country.Code,!world,animate);
    }
    // Countries with servers, for the globe.
    internal static Dictionary<string,Place> Places(Subscription s,Func<int,int?> ms,Func<int,bool> waiting)=>
        Enumerable.Range(0,s.Nodes.Count).GroupBy(i=>Countries.Of(s.Nodes[i])).Where(g=>g.Key!=Countries.Unknown)
            .ToDictionary(g=>g.Key.Code,g=>{
                int? best=g.Select(ms).Where(x=>x>0).Min();
                return new Place(g.Key.Name,Ui.Count(g.Count(),"сервер","сервера","серверов")+(best!=null?$", {best} мс":""),best,best==null && g.Any(waiting));
            });
    // On a small screen the lists need the room more than the globe.
    void FitHero(object sender,SizeChangedEventArgs e)
    {
        bool small=e.NewSize.Height<690;
        Stage.Height=small?178:242;Now.Margin=new(0,small?32:48,0,0);Quota.Margin=new(0,0,0,small?14:20);
        Map.Fold=54+Stage.Height+8;FitName();
    }
    // A long name gets smaller letters instead of dots at the end.
    void FitName()
    {
        double size=Stage.Height<200?36:46;
        PlaceText.FontSize=PlaceText.Text.Length>16?size*.66:PlaceText.Text.Length>13?size*.8:size;
    }

    void OpenMap(bool open)
    {
        if(Map.IsOpen==open)return;
        bool animate=IsLoaded && Motion.On;
        Map.Expand(open,animate);
        // The lists step aside, the name of the country stays where it was.
        void Turn(FrameworkElement part,bool on)
        {
            part.IsHitTestVisible=on;
            if(on)part.Visibility=Visibility.Visible;
            if(!animate){part.BeginAnimation(OpacityProperty,null);part.Opacity=on?1:0;if(!on)part.Visibility=Visibility.Hidden;return;}
            var fade=new DoubleAnimation(on?1:0,TimeSpan.FromMilliseconds(on?300:180)){BeginTime=TimeSpan.FromMilliseconds(on?260:0)};
            fade.Completed+=(_,_)=>{if(!on && Map.IsOpen==open)part.Visibility=Visibility.Hidden;};
            part.BeginAnimation(OpacityProperty,fade);
        }
        foreach(var part in new FrameworkElement[]{Below,Quota,Controls,MapButton})if(current!=null || !open)Turn(part,!open);
        Turn(MapBar,open);
        Motion.To(BelowShift,TranslateTransform.YProperty,open?26:0,open?220:460,Motion.Out,animate);
        if(open)MapDone.Focus();else MapButton.Focus();
    }
    void MapClick(object sender,RoutedEventArgs e)=>OpenMap(!Map.IsOpen);
    void MapAutoClick(object sender,RoutedEventArgs e)=>PickCountry("");
    void Nearer(object sender,RoutedEventArgs e)=>Map.Zoom(1.5,true);
    void Farther(object sender,RoutedEventArgs e)=>Map.Zoom(1/1.5,true);

    void PickCountry(string code)
    {
        if(current is not {} s||blocked)return;
        var next=s with {Automatic=true,Area=code};
        if(live==null && next.Ping is {} ping)next=next.WithPing(ping);
        view=code;
        Change(next,(code==""?"Автовыбор среди всех стран.":"Страна  ·  "+Countries.Get(code).Name+".")+" Для работающих правил нажми «Применить» в основном окне.");
        ServerScroll.ScrollToTop();
    }
    void PickServer(int index)
    {
        if(current is not {} s||blocked||index>=s.Nodes.Count)return;
        var next=s with {Index=index,Automatic=false};
        string to=Countries.Of(s.Nodes[index]).Code;
        if(Filter.Text.Trim()=="")view=to;
        Change(next,"Выбран сервер «"+s.Nodes[index].Caption+"». Для работающих правил нажми «Применить» в основном окне.");
    }

    void Save(Subscription next,string message)
    {
        if(!preview)store.Save(next);
        if(current==null || !ReferenceEquals(current.Nodes,next.Nodes)){countryTiles.Clear();serverTiles.Clear();}
        current=next;
        unreadable=false;
        if(view!="" && !next.Nodes.Any(n=>Countries.Of(n).Code==view))view=Home();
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

    // open: the lists still react, only one operation at a time may run.
    async Task Work(string progress,Func<CancellationToken,Task> run,bool open=false)
    {
        if(working||preview)return;
        working=true;
        void Lock(bool free)
        {
            blocked=!free && !open;
            Controls.IsEnabled=Lists.IsEnabled=free||open;
            Update.IsEnabled=Replace.IsEnabled=Remove.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=free;
            PingButton.IsEnabled=free||open;
        }
        Lock(false);
        Message(progress);
        var ct=lifetime.Token;
        try{await run(ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(InvalidDataException e){Message(e.Message,true);}
        catch{Message("Не удалось завершить операцию. Проверь файл, доступ к сети и компоненты Moonlithe.",true);}
        finally
        {
            working=false;
            Lock(true);
            if(!ct.IsCancellationRequested)Draw();
        }
    }
    // A new list is measured at once: the tiles fill in while the user is already choosing.
    async Task MeasureNew(Subscription? before)
    {
        if(!lifetime.IsCancellationRequested && current is {Ping:null} s && !ReferenceEquals(s,before))await Work("Измеряю пинг…",ct=>Measure(s,ct),true);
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
            if(SubscriptionParser.IsOpen(text) && !Confirm("Ссылка без шифрования (http://). Любой на пути к "+uri.IdnHost+" может увидеть её и подменить серверы. Всё равно загрузить?"))
            {Message("Импорт отменён.");return;}
            try{next=await SubscriptionClient.Fetch(text,send,cancel);}
            catch(InvalidDataException e) when(!send && e.Message==SubscriptionParser.Device)
            {
                if(!Confirm("Провайдер "+uri.IdnHost+" выдаёт серверы только с идентификатором устройства. Передать новый идентификатор Moonlithe сейчас и при обновлениях? Он может занять место в тарифе. Данные Happ не используются."))throw;
                next=await SubscriptionClient.Fetch(text,true,cancel);
            }
        }
        else next=await Task.Run(()=>SubscriptionParser.Parse(text),cancel);
        cancel.ThrowIfCancellationRequested();
        next=await SubscriptionClient.CheckEngine(next);
        cancel.ThrowIfCancellationRequested();
        expanded=false;
        Filter.Clear();
        view="";
        Save(next with {Active=true,Automatic=true},$"Добавлено серверов — {next.Nodes.Count}."+
            (next.Skipped>0?$" Пропущено записей — {next.Skipped}.":"")+" Выбери страну или оставь автовыбор.");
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
        await MeasureNew(null);
    }

    async void ImportClick(object sender,RoutedEventArgs e)
    {
        string raw=Input.Password;var before=current;
        await Work("Проверяю подписку…",ct=>Add(raw,ct));
        await MeasureNew(before);
    }

    async void FromFile(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Title="Добавить подписку",Filter="Подписка|*.txt;*.json;*.yaml;*.yml;*.conf|Все файлы|*.*"};
        if(dlg.ShowDialog(this)!=true)return;
        var before=current;
        await Work("Проверяю файл…",async ct=>{
            if(new FileInfo(dlg.FileName).Length>SubscriptionParser.MaxBytes)
                throw new InvalidDataException("Предел размера файла — 2 МБ.");
            var text=await File.ReadAllTextAsync(dlg.FileName,new UTF8Encoding(false,true),ct);
            if(SubscriptionParser.IsLink(SubscriptionParser.Clean(text)) && !Confirm("Файл содержит ссылку. Запросить подписку у "+SubscriptionParser.Link(text.Trim()).IdnHost+"?"))
            {Message("Импорт отменён.");return;}
            await Add(text,ct);
        });
        await MeasureNew(before);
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

    async Task<Subscription?> Measure(Subscription s,CancellationToken cancel,bool automatic=false)
    {
        using var source=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        pingCancel=source;
        live=[];
        DrawLists();
        Message(automatic?"Проверяю лучшие серверы…":"Проверяю каждый сервер подписки. Страну можно выбрать, не дожидаясь конца.");
        try
        {
            var progress=new Progress<PingResult>(result=>{
                if(pingCancel!=source||source.IsCancellationRequested||live==null)return;
                live[result.Index]=result.Milliseconds;
                DrawLists();
            });
            var report=await PingTest.Run(s,progress,source.Token,automatic,()=>Message("Проверяю весь список…"));
            source.Token.ThrowIfCancellationRequested();
            pingCancel=null;live=null;
            // The user may have chosen another country meanwhile. The list itself is the same.
            var next=(current!=null && ReferenceEquals(current.Nodes,s.Nodes)?current:s).WithPing(report);
            string message=report.Best==null?PingTest.NoAnswer:$"Ответили {report.Successes} из {s.Nodes.Count}."+
                (next.Automatic && next.Best==null?" Серверы выбранной страны не отвечают, выбери другую.":
                next.Automatic?" Сейчас самый быстрый  ·  "+next.Selected.Caption+".":" Выбор вручную сохранён.")+(report.ViaHapp?" Тест шёл через Happ.":"");
            Save(next,message);
            if(report.Best==null || next.Automatic && next.Best==null)Message(message,true);
            return next;
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested)
        {
            Message("Тест отменён. Предыдущий выбор и результаты сохранены.");
            return null;
        }
        finally{pingCancel=null;live=null;}
    }

    async void MeasureClick(object sender,RoutedEventArgs e)
    {
        if(pingCancel!=null){pingCancel.Cancel();return;}
        if(current is not {} s)return;
        await Work("Измеряю пинг…",ct=>Measure(s,ct),true);
    }

    async void TestClick(object sender,RoutedEventArgs e)
    {
        if(current is not {} s)return;
        await Work("Проверяю HTTPS через сервер без изменения системных маршрутов…",async ct=>{
            if(s.NeedsPing(TunnelGuard.HappActive()))
            {
                if(await Measure(s,ct,true) is not {} next)return;
                s=next;
            }
            var node=s.Choose();
            Message("Проверяю HTTPS   ·   "+node.Caption);
            var result=await NodeCheck.Run(node,ct);
            ct.ThrowIfCancellationRequested();
            var context=TunnelGuard.HappActive()?" Тест проходил через действующий Happ.":"";
            Message(node.Caption+"   ·   "+result.Detail+context,!result.Success);
            if(result.Success)Result.Foreground=Color("Mint");
        });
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
        try{store.Clear();current=null;view="";countryTiles.Clear();serverTiles.Clear();unreadable=false;Draw();Message("Подписка удалена из Moonlithe.");}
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
    void Search(object sender,TextChangedEventArgs e){if(ServerList!=null){DrawLists();CountryScroll.ScrollToTop();ServerScroll.ScrollToTop();}}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void DoneClick(object sender,RoutedEventArgs e)=>Close();
    void HandleKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){if(Map.IsOpen)OpenMap(false);else if(pingCancel!=null)pingCancel.Cancel();else Close();}
        if(Map.IsOpen && e.Key is Key.OemPlus or Key.Add)Map.Zoom(1.5,true);
        if(Map.IsOpen && e.Key is Key.OemMinus or Key.Subtract)Map.Zoom(1/1.5,true);
        if(e.Key==Key.Enter && Input.IsKeyboardFocused && !working)ImportClick(this,e);
    }
}
