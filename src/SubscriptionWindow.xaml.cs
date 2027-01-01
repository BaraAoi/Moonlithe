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
    bool working,unreadable;
    // What the field for a link does while a list is already there.
    enum Import {None,Add,Replace}
    Import import;
    // The subscription that is shown. Minus one means all of them, or the only one.
    int tab=-1;
    CancellationTokenSource? pingCancel;
    // Results of the running test. Unfinished servers have no entry.
    Dictionary<int,int?>? live;
    // The country whose servers are on the right. Empty means all of them.
    string view="";
    string? emblem;
    bool blocked;
    readonly Dictionary<string,PlaceTile> countryTiles=[],serverTiles=[],tabTiles=[];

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
        tab=current?.Only??-1;
        view=Home()??"";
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
    // Null: the choice was made in another subscription than the one that is shown.
    string? Home()=>current is not {} s?"":s.Automatic?(s.Only??-1)==tab?s.Area:null:Shown(s.Index)?Countries.Of(s.Selected).Code:null;
    bool Shown(int i)=>tab<0 || current!.PartOf(i)==tab;
    // The subscription that buttons work with. Null while all of them are shown.
    Origin? About=>current is not {} s?null:s.Parts==null?s:tab>=0?s.Parts[tab]:null;
    int? Ms(int i)=>live!=null?live.GetValueOrDefault(i):current?.Ping?.Ms[i];
    bool Waiting(int i)=>live!=null?!live.ContainsKey(i):current?.Ping is not {} ping || ping.Recheck && ping.Ms[i]==null;
    // The server that is or will be used, as far as it is known.
    int? Chosen(Subscription s)=>!s.Automatic?s.Index:Best(Enumerable.Range(0,s.Nodes.Count).Where(s.Allowed));
    int? Best(IEnumerable<int> nodes)=>nodes.Where(i=>Ms(i)>0 && current!.Usable(i)).OrderBy(i=>current!.Nodes[i].Weak).ThenBy(i=>Ms(i)).Select(i=>(int?)i).FirstOrDefault();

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
        ImportPanel.Visibility=ShowIf(s==null||import!=Import.None||pending);
        var about=About;
        More.Visibility=ShowIf(!pending && s!=null);Replace.Visibility=ShowIf(!pending && about!=null);
        More.Content=import==Import.Add?"Свернуть":"Добавить";Ui.Icon(More,import==Import.Add?"x":"plus");
        Replace.Content=import==Import.Replace?"Свернуть":"Заменить";
        Remove.Visibility=ShowIf(unreadable||about!=null);
        InputHint.Text=import==Import.Replace && about!=null?"Новая ссылка вместо «"+about.Title+"»":"Вставь ссылку на подписку или на сервер";
        ShowImportButton();
        PendingRow.Visibility=ShowIf(pending);
        if(pending)
        {
            try{PendingInfo.Text=SubscriptionParser.Link(store.PendingUrl()).IdnHost+"   ·   Ссылка скрыта";}
            catch{PendingInfo.Text="Ссылка недоступна в этой учётной записи Windows";}
        }
        var sources=(about!=null?[about]:s?.Origins??[]).Where(x=>x.Source!=null).ToArray();
        Update.Visibility=AutoUpdate.Visibility=ShowIf(sources.Length>0);
        Traffic.Visibility=ShowIf(about?.Total>0);
        DrawTabs();
        if(s==null)
        {
            TitleText.Text="";TitleInfo.Text="";NameButton.Visibility=Visibility.Collapsed;Nothing.Visibility=Visibility.Collapsed;
            DrawHero(IsLoaded);
            return;
        }
        TitleText.Text=about?.Title??s.Title;
        NameButton.Visibility=ShowIf(about!=null && NameBox.Visibility!=Visibility.Visible);
        TitleInfo.Text=Ui.Count(about is Part {Count:var own}?own:s.Nodes.Count,"сервер","сервера","серверов")+(about!=null?$", обновлено {about.Updated.ToLocalTime():dd.MM в HH:mm}":"");
        Head.ToolTip=about==null?null:(about.DeviceLimit?"Лимит устройств включён":about.Source!=null?"Лимит устройств неизвестен":"Из файла или ключа")+
            (about.SendDeviceId?"\nHWID передаётся":about.Source!=null?"\nБез HWID":"");
        if(about!=null)
        {
            Usage.Text=about.Traffic!=""?about.Traffic:about.Term!=""?about.Term:about.Usage;
            Term.Text=about.Traffic!=""?about.Term:"";
            Usage.Foreground=Color(about.Expired && about.Traffic==""?"Warn":"Muted");Term.Foreground=Color(about.Expired?"Warn":"Muted");
        }
        else
        {
            var over=s.Origins.Where(x=>x.Expired).Select(x=>"«"+x.Title+"»").ToArray();
            Usage.Text=over.Length==0?"":(over.Length==1?"Истекла подписка ":"Истекли подписки ")+string.Join(", ",over);
            Term.Text="";Usage.Foreground=Color("Warn");
        }
        if(about?.Total is >0 and var total)
        {
            double part=Math.Clamp((double)((about.Download??0)+(about.Upload??0))/total,0,1);
            TrafficFill.Width=Math.Max(part>0?4:0,Quota.Width*part);
            TrafficFill.Background=Color(part>.95?"Danger":part>.8?"Warn":"Mark");
        }
        Use.IsChecked=s.Active;
        AutoUpdate.IsChecked=sources.Length>0 && sources.All(x=>x.Refresh);
        AutoUpdate.ToolTip=(sources.Length==1?$"Каждые {sources[0].Interval} ч, пока":"По расписанию каждой подписки, пока")+" запущено основное окно Moonlithe.";
        DrawLists();
    }

    void DrawTabs()
    {
        var s=current;
        // In a small window the field for a link takes this place.
        TabScroll.Visibility=ShowIf(s?.Parts!=null && (import==Import.None || Stage.Height>200));
        if(s?.Parts is not {} parts){tabTiles.Clear();Tabs.Show([],null);return;}
        var tiles=new List<(string,FrameworkElement)>();
        foreach(int part in (moved??Enumerable.Range(0,parts.Count)).Prepend(-1))
        {
            if(!tabTiles.TryGetValue(part.ToString(),out var tile))
            {
                var made=tabTiles[part.ToString()]=tile=new PlaceTile(null,false);
                // The number of a tile changes together with its place.
                tile.Click+=(_,_)=>{if(tabTiles.FirstOrDefault(x=>x.Value==made).Key is string key)PickTab(int.Parse(key));};
            }
            var nodes=Enumerable.Range(0,s.Nodes.Count).Where(n=>part<0 || s.PartOf(n)==part).ToArray();
            int? best=Best(nodes);
            bool over=part>=0 && parts[part].Expired;
            tile.Show(part<0?"Все подписки":parts[part].Title,over?"Срок истёк":Ui.Count(nodes.Length,"сервер","сервера","серверов"),
                best is int b?Ms(b):null,over||nodes.Any(Waiting),over?"Серверы этой подписки не участвуют в автовыборе. Обнови её или замени ссылку.":"");
            if(part>=0)tile.ToolTip??="Перетащи, чтобы изменить порядок. С клавиатуры: Alt и стрелки.";
            tiles.Add((part.ToString(),tile));
        }
        Tabs.MaxColumns=Math.Clamp(tiles.Count,2,4);
        Tabs.Show(tiles,tab.ToString());
    }
    void PickTab(int part)
    {
        if(blocked||tab==part)return;
        CloseName();
        tab=part;import=Import.None;Input.Clear();SendId.IsChecked=false;
        view=Home()??"";
        Draw();
        CountryScroll.ScrollToTop();ServerScroll.ScrollToTop();
    }

    // Called for every new result of the test, so it changes the tiles in place.
    void DrawLists()
    {
        if(current is not {} s)return;
        if(live!=null)DrawTabs();
        string q=Filter.Text.Trim();
        Hint.Visibility=ShowIf(q=="");
        bool Found(int i)
        {
            var n=s.Nodes[i];
            return (n.Name+" "+Countries.Of(n).Name+" "+n.Protocol+" "+n.Transport+" "+n.Security).Contains(q,StringComparison.OrdinalIgnoreCase);
        }
        var all=Enumerable.Range(0,s.Nodes.Count).Where(Shown).ToArray();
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
            auto.Show("Автовыбор",best is int i?"Самый быстрый сервер  ·  "+Countries.Of(s.Nodes[i]).Name:tab<0?"Самый быстрый сервер из всех стран":"Самый быстрый сервер этой подписки",best is int b?Ms(b):null,all.Any(Waiting));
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
            tile.Show(node.Caption,(s.Parts!=null && tab<0?s.OriginOf(i).Title+"  ·  ":"")+node.Protocol+"  ·  "+node.Transport+(node.Security=="VLESS Encryption"?"  ·  Encryption":"  ·  "+node.Security),Ms(i),Waiting(i),node.Warning);
            servers.Add((i.ToString(),tile));
        }
        ServerList.Show(servers,!s.Automatic?s.Index.ToString():(s.Only??-1)==tab && view==s.Area?"":null);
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
        Map.Show(s==null?[]:Places(s,Ms,Waiting,Shown),country==Countries.Unknown?"":country.Code,!world,animate);
    }
    // Countries with servers, for the globe.
    internal static Dictionary<string,Place> Places(Subscription s,Func<int,int?> ms,Func<int,bool> waiting,Func<int,bool>? shown=null)=>
        Enumerable.Range(0,s.Nodes.Count).Where(shown??(_=>true)).GroupBy(i=>Countries.Of(s.Nodes[i])).Where(g=>g.Key!=Countries.Unknown)
            .ToDictionary(g=>g.Key.Code,g=>{
                int? best=g.Select(ms).Where(x=>x>0).Min();
                return new Place(g.Key.Name,Ui.Count(g.Count(),"сервер","сервера","серверов")+(best!=null?$", {best} мс":""),best,best==null && g.Any(waiting));
            });
    // On a small screen the lists need the room more than the globe.
    void FitHero(object sender,SizeChangedEventArgs e)
    {
        bool small=e.NewSize.Height<690;
        Stage.Height=small?178:242;Now.Margin=new(0,small?32:48,0,0);Quota.Margin=new(0,0,0,small?14:20);
        Map.Fold=54+Stage.Height+8;FitName();DrawTabs();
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
        var next=s with {Automatic=true,Area=code,Only=tab<0?null:tab};
        if(live==null && next.Ping is {} ping)next=next.WithPing(ping);
        view=code;
        Change(next,(code==""?"Автовыбор среди всех стран":"Страна  ·  "+Countries.Get(code).Name)+(tab>=0?", подписка «"+s.Parts![tab].Title+"».":".")+" Для работающих правил нажми «Применить» в основном окне.");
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
        if(next.Parts==null || tab>=next.Parts.Count)tab=-1;
        if(view!="" && !Enumerable.Range(0,next.Nodes.Count).Any(i=>Shown(i) && Countries.Of(next.Nodes[i]).Code==view))view=Home()??"";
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
            Controls.IsEnabled=Lists.IsEnabled=Tabs.IsEnabled=free||open;
            Update.IsEnabled=More.IsEnabled=Replace.IsEnabled=Remove.IsEnabled=NameButton.IsEnabled=ImportPanel.IsEnabled=Test.IsEnabled=free;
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
        if(!lifetime.IsCancellationRequested && current is {} s && s.Ping?.Recheck!=false && !ReferenceEquals(s.Nodes,before?.Nodes))await Work("Измеряю пинг…",ct=>Measure(s,ct),true);
    }

    async Task Add(string raw,CancellationToken cancel,bool fromPending=false)
    {
        var text=SubscriptionParser.Clean(raw);
        // The place of the subscription that gets a new link. Minus one: the new one stands next to the others.
        int place=current==null||import!=Import.Replace?-1:Math.Max(0,tab);
        if((unreadable||place>=0) && !Confirm(unreadable?"Заменить подписку после успешной проверки? Профиль WireGuard останется на диске.":
            "Заменить «"+current!.Origins[place].Title+"» после успешной проверки? Другие подписки и профиль WireGuard останутся."))
        {Message("Замена отменена.");return;}
        if(place<0 && current!=null && current.Origins.ToList().FindIndex(x=>x.Source==text) is >=0 and int same)
        {
            var fresh=await SubscriptionClient.Update(current.Take(same),cancel);
            cancel.ThrowIfCancellationRequested();
            if(fromPending)File.Delete(store.Pending);
            Finish(same,current.Put(same,fresh),"Эта подписка уже есть. Список обновлён, серверов — "+fresh.Nodes.Count+".");
            return;
        }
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
        string added=$"Добавлено серверов — {next.Nodes.Count}."+(next.Skipped>0?$" Пропущено записей — {next.Skipped}.":"");
        if(current is not {} old)Finish(-1,next with {Active=true,Automatic=true},added+" Выбери страну или оставь автовыбор.");
        else if(place<0)Finish(old.Origins.Count,old.Add(next),added+" Прежние подписки и выбор сервера не изменились.");
        else Finish(place,old.Put(place,next,true),added+" Прежняя ссылка убрана.");
        if(fromPending || next.Source!=null)File.Delete(store.Pending);
        SendId.IsChecked=false;
        Input.Clear();
    }
    // Show the subscription that has just appeared or changed.
    void Finish(int part,Subscription next,string message)
    {
        // Checked before the file is touched: together there may be too many servers.
        next.Validate();
        import=Import.None;tab=part;view="";
        Filter.Clear();Input.Clear();
        Save(next,message);
    }

    async void PendingClick(object sender,RoutedEventArgs e)
    {
        using var entry=Input.SecurePassword;
        if(entry.Length!=0){ImportClick(sender,e);return;}
        var before=current;
        await Work("Запрашиваю список по сохранённой ссылке…",ct=>Add(store.PendingUrl(),ct,true));
        PendingCheck.Content="Повторить для сохранённой";
        await MeasureNew(before);
    }

    async void ImportClick(object sender,RoutedEventArgs e)
    {
        string raw=Input.Password;var before=current;
        await Work("Проверяю подписку…",ct=>Add(raw,ct));
        await MeasureNew(before);
    }

    async void FromFile(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Title="Добавить подписку",Filter="Подписка или QR-код|*.txt;*.json;*.yaml;*.yml;*.conf;*.png;*.jpg;*.jpeg;*.bmp;*.gif|Все файлы|*.*"};
        if(dlg.ShowDialog(this)!=true)return;
        var before=current;
        await Work("Проверяю файл…",async ct=>{
            if(Path.GetExtension(dlg.FileName).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif")
            {await AddCode(await Task.Run(()=>QrCode.ReadPicture(dlg.FileName),ct),"на картинке",ct);return;}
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
        if(current is not {} s)return;
        int[] parts=Enumerable.Range(0,s.Origins.Count).Where(i=>s.Origins[i].Source!=null && (tab<0||i==tab)).ToArray();
        if(parts.Length==0)return;
        await Work("Обновляю список, сохраняя выбор сервера…",async ct=>{
            // One provider that does not answer must not stop the others.
            List<string> failed=[];
            int servers=0,skipped=0;
            foreach(int part in parts)
            {
                string title=current!.Origins[part].Title;
                if(parts.Length>1)Message("Обновляю «"+title+"»…");
                try
                {
                    var fresh=await SubscriptionClient.Update(current.Take(part),ct);
                    ct.ThrowIfCancellationRequested();
                    Save(current.Put(part,fresh),"");
                    servers+=fresh.Nodes.Count;skipped+=fresh.Skipped;
                }
                catch(InvalidDataException e) when(parts.Length>1){failed.Add("«"+title+"»: "+e.Message);}
            }
            if(failed.Count>0)Message((failed.Count==parts.Length?"":$"Обновлено {parts.Length-failed.Count} из {parts.Length}. ")+string.Join(" ",failed),true);
            else Message($"Серверов — {servers}. Пропущено записей — {skipped}. Выбор сохранён.");
        });
    }

    async Task<Subscription?> Measure(Subscription s,CancellationToken cancel,bool automatic=false)
    {
        using var source=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        pingCancel=source;
        live=[];
        DrawLists();
        Message(automatic?"Проверяю лучшие серверы…":(s.Parts==null?"Проверяю каждый сервер подписки.":"Проверяю серверы всех подписок.")+" Страну можно выбрать, не дожидаясь конца.");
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
        if(current is not {} s)return;
        bool on=AutoUpdate.IsChecked==true;
        Change(s.Parts==null?s with {Refresh=on}:s with {Parts=s.Parts.Select((x,i)=>x.Source!=null && (tab<0||i==tab)?x with {Refresh=on}:x).ToList()},"Настройки обновления сохранены.");
    }
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(About is Part part && current is {} s)
        {
            if(blocked||!preview && !Confirm("Удалить подписку «"+part.Title+"» из Moonlithe? Остальные останутся."))return;
            int gone=tab;
            bool chosen=s.PartOf(s.Index)==gone && !s.Automatic || s.Only==gone;
            tab=-1;view="";import=Import.None;
            Change(s.Drop(gone)!,"Подписка «"+part.Title+"» удалена."+(chosen?" Включён автовыбор среди остальных.":""));
            return;
        }
        if(preview||!Confirm("Удалить подписку из Moonlithe? При следующем применении правил будет использоваться WireGuard, если он добавлен."))return;
        try{store.Clear();current=null;view="";tab=-1;import=Import.None;countryTiles.Clear();serverTiles.Clear();unreadable=false;Draw();Message("Подписка удалена из Moonlithe.");}
        catch{Message("Не удалось удалить подписку.",true);}
    }
    void DropPending(object sender,RoutedEventArgs e)
    {
        if(preview||!Confirm("Удалить сохранённую ссылку из Moonlithe?"))return;
        try{File.Delete(store.Pending);Draw();Message("Ссылка удалена.");}catch{Message("Не удалось удалить ссылку.",true);}
    }
    void Turn(Import what){import=import==what?Import.None:what;SendId.IsChecked=false;Input.Clear();Draw();if(import!=Import.None)Input.Focus();}
    void ReplaceClick(object sender,RoutedEventArgs e)=>Turn(Import.Replace);
    void MoreClick(object sender,RoutedEventArgs e)=>Turn(Import.Add);
    void ShowImportButton()
    {
        using var value=Input.SecurePassword;
        ImportButton.Content=import==Import.Replace?"Заменить":value.Length==0?"Добавить":"Добавить введённую";
        Ui.Icon(ImportButton,import==Import.Replace?"refresh":"plus");
    }
    void InputChanged(object sender,RoutedEventArgs e)
    {
        using var value=Input.SecurePassword;
        if(InputHint!=null)InputHint.Visibility=ShowIf(value.Length==0);
        PendingCheck.IsEnabled=value.Length==0;
        PendingRow.Opacity=value.Length==0?1:0.6;
        if(ImportButton!=null)ShowImportButton();
    }
    void Search(object sender,TextChangedEventArgs e){if(ServerList!=null){DrawLists();CountryScroll.ScrollToTop();ServerScroll.ScrollToTop();}}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void DoneClick(object sender,RoutedEventArgs e)=>Close();
    void HandleKey(object sender,KeyEventArgs e)
    {
        if(NameBox.IsKeyboardFocused)return;
        if(e.Key==Key.Escape){if(moved!=null)Release(false);else if(Map.IsOpen)OpenMap(false);else if(pingCancel!=null)pingCancel.Cancel();else Close();}
        if(Map.IsOpen && e.Key is Key.OemPlus or Key.Add)Map.Zoom(1.5,true);
        if(Map.IsOpen && e.Key is Key.OemMinus or Key.Subtract)Map.Zoom(1/1.5,true);
        if(e.Key==Key.Enter && Input.IsKeyboardFocused && !working)ImportClick(this,e);
    }
}
