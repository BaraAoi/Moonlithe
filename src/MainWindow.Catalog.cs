using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Moonlithe;

public partial class MainWindow
{
    internal static List<Rule> BrowserRules()=>Catalog.Services.Where(s=>s.Name is "Яндекс" or "ANANTA")
        .Select(s=>Rule.Create(s.Name,s.Sites,Route.Vpn)).ToList();

    void OpenSites(object sender,RoutedEventArgs e)
    {
        if(preview)return;
        try{Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--edge"){UseShellExecute=false})?.Dispose();}
        catch(Exception){Error("Не удалось открыть отдельное окно Edge.");}
    }

    async void CheckSites(object sender,RoutedEventArgs e)
    {
        if(preview)return;
        int version=networkVersion;
        SiteStatus.Visibility=Visibility.Visible;SiteButton.IsEnabled=false;
        SiteStatus.Foreground=Brush("Muted");
        SiteStatus.Text="Проверяю страницы, скрипты и стили…";
        try
        {
            var results=await SiteCheck.Run(0,lifetime.Token);
            if(version!=networkVersion){SiteStatus.Text="Маршруты изменились. Повтори проверку.";return;}
            SiteStatus.Foreground=Brush(results.All(r=>r.Success)?"Mint":"Warn");
            SiteStatus.Text=string.Join("\n",results.Select(r=>r.ToString()))+
                "\nПроверены ресурсы страниц. Вход в аккаунт и воспроизведение видео не проверялись.";
        }
        catch(Exception){SiteStatus.Foreground=Brush("Warn");SiteStatus.Text="Проверка прервана. Проверь установку Microsoft Edge WebView2.";}
        finally{SiteButton.IsEnabled=true;}
    }

    void AddSites(object sender,RoutedEventArgs e)
    {
        if(!HasVpn && !preview){Error("Сначала подключи сервер VPN.");return;}
        try
        {
            var p=settings.Profile(false);
            var claimed=p.Rules.SelectMany(r=>r.Targets()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var sites=BrowserRules();
            if(sites.SelectMany(r=>r.Domains).Any(claimed.Contains))
                throw new InvalidDataException("Часть адресов уже есть в правилах. Отредактируй их в «Маршрутах» или добавь недостающие через «Добавить».");
            p.Rules.InsertRange(0,sites);
            settings.Rules=p.Validated().Rules;
            ShowPage(0);FindBox.Clear();ListScroll.ScrollToTop();Changed();
        }
        catch(InvalidDataException ex){Error(ex.Message);}
    }

    internal static void AssignMedia(Profile profile)
    {
        var discord=profile.Rules.FirstOrDefault(r=>r.Domains.Contains("discord.com") &&
            r.Apps.Contains("Discord.exe",StringComparer.OrdinalIgnoreCase))
            ??throw new InvalidDataException("Нужно правило с discord.com и Discord.exe.");
        var media=profile.Rules.FirstOrDefault(r=>r.Domains.Contains("discord.media"));
        if(media!=null && media!=discord && media.Targets().Count()>1)
            throw new InvalidDataException("У discord.media есть общее правило с другими адресами. Сначала выдели голос в отдельное правило.");
        if(media==null){discord.Domains=[..discord.Domains,"discord.media"];media=discord;}
        foreach(var rule in new[]{discord,media})
        {
            rule.Mode=Route.Dpi;
            rule.Strategy=Strategies.Initial;
        }
        profile.Validated();
    }

    void MediaRoute(object sender,RoutedEventArgs e)
    {
        try
        {
            if(settings.AlternateDpi)throw new InvalidDataException("В настройках вместо «Только ByeDPI» выбери «По правилам».");
            if(settings.OriginalZapret && settings.DpiStrategy!=Strategies.Initial)
                throw new InvalidDataException("В полном профиле выбери ALT7 в настройках или отключи полный профиль.");
            var p=settings.Profile(false);
            AssignMedia(p);
            settings.Rules=p.Rules;ShowPage(0);FindBox.Clear();ListScroll.ScrollToTop();Changed();
        }
        catch(InvalidDataException ex){Error(ex.Message);}
    }
    sealed record Choice(string Key,string Label);
    bool appCatalog;
    List<string> running=[];

    string ModuleLabel(Rule rule)
    {
        if(session.Active && !dirty && rule.Mode==Route.Vpn && rule.ServerId=="" && rule.Domains.Contains("youtube.com") &&
            videoNode!=null && subscription is {Active:true,Automatic:true} &&
            subscription.Nodes.FirstOrDefault(n=>Profile.NodeKey(n)==videoNode) is {} chosen)
            return "Авто · "+chosen.Caption+"  ·  ";
        if(rule.Mode==Route.Dpi && rule.Domains.Length==0)
            return rule.GentleDpi||settings.AlternateDpi?"ByeDPI мягкий  ·  ":"ByeDPI  ·  ";
        if(rule.Mode==Route.Dpi && !settings.OriginalZapret && !settings.AlternateDpi && rule.Strategy!=Strategies.Auto && rule.Domains.Length>0)
            return rule.Strategy+"  ·  ";
        if(rule.Mode!=Route.Vpn || rule.ServerId=="")return "";
        return (subscription?.Nodes.FirstOrDefault(n=>Profile.NodeKey(n)==rule.ServerId)?.Caption??"Сервер недоступен")+"  ·  ";
    }

    // Reading the files of programs takes a moment, so letters are shown first.
    async void LoadIcons(IEnumerable<string> apps)
    {
        if(preview || !await Task.Run(()=>AppIcons.Load(apps)) || lifetime.IsCancellationRequested)return;
        BuildRows(true);
        if(Overlay.IsVisible && appCatalog)CatalogSearch(null,null);
    }

    void InitCatalog(Rule? rule)
    {
        List<Choice> nodes=[new("","Общий выбор VPN")];
        if(subscription?.Active==true)
            foreach(var (key,node,from) in subscription.Named())
                nodes.Add(new(key,node.Caption+(subscription.Parts!=null?"   ·   "+from.Title:"")));
        if(rule!=null && nodes.All(n=>n.Key!=rule.ServerId))nodes.Add(new(rule.ServerId,"Сервер недоступен"));
        EditServer.ItemsSource=nodes;
        EditServer.SelectedValue=rule?.ServerId??"";
        EditStrategy.ItemsSource=Strategies.Names.Select(n=>new Choice(n,n)).Prepend(new(Strategies.Auto,"Общая стратегия")).ToArray();
        EditStrategy.SelectedValue=rule?.Strategy??Strategies.Auto;
        EditAppStrategy.ItemsSource=new Choice[]{new("standard","Обычный"),new("gentle","Мягкий")};
        EditAppStrategy.SelectedValue=rule?.GentleDpi==true?"gentle":"standard";
        appCatalog=rule is {Domains.Length:0,Apps.Length:>0};
        running=[];
        EditRouteOptions(EditMode.Value);
    }

    void TargetsChanged(object sender,TextChangedEventArgs e)
    {
        if(AppChoice!=null && EditMode!=null)EditRouteOptions(EditMode.Value);
    }

    void EditRouteOptions(Route mode)
    {
        ServerChoice.Visibility=ShowIf(mode==Route.Vpn);
        var targets=EditTargets.Text.Split(['\r','\n',',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        bool IsApp(string x)=>x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||System.Net.IPAddress.TryParse(x,out _);
        bool domains=targets.Length==0 || targets.Any(x=>!IsApp(x));
        bool apps=targets.Length==0?appCatalog:targets.Any(x=>IsApp(x) &&
            !(x.Equals("Discord.exe",StringComparison.OrdinalIgnoreCase) && targets.Contains("discord.com")));
        StrategyChoice.Visibility=ShowIf(domains && mode==Route.Dpi && !settings.OriginalZapret && !settings.AlternateDpi);
        AppChoice.Visibility=ShowIf(apps && mode==Route.Dpi && !settings.AlternateDpi);
        EditHint.Foreground=Brush("Muted");
        PresetMode.Set(mode);
        EditHint.Text=mode==Route.Dpi?settings.AlternateDpi?"В настройках выбран только ByeDPI.":
            settings.OriginalZapret?"Включены общие списки оригинальной сборки. Стратегия задаётся в настройках.":
            "Для доменов доступен zapret. Для отдельных .exe и IP работает ByeDPI.":Ui.Hint(mode);
        CatalogSearch(null,null);
    }

    void CatalogTab(object sender,RoutedEventArgs e)
    {
        appCatalog=sender==AppsTab;
        if(appCatalog && Fresh)EditMode.Set(Route.Vpn);
        EditRouteOptions(EditMode.Value);
        PresetSearch.Clear();PresetScroll.ScrollToTop();PresetSearch.Focus();
    }
    // Nothing is entered yet, so one click makes the whole rule.
    bool Fresh=>editing<0 && string.IsNullOrWhiteSpace(EditTargets.Text) && string.IsNullOrWhiteSpace(EditName.Text);

    // The dialog has two sides: the catalog and the rule itself.
    void ShowForm(bool form,bool animate=true)
    {
        CatalogPanel.Visibility=ShowIf(!form);FormPanel.Visibility=ShowIf(form);
        RuleDialog.Width=form?600:840;
        RuleDialog.MaxHeight=form?double.PositiveInfinity:640;
        RuleDialog.VerticalAlignment=form?VerticalAlignment.Center:VerticalAlignment.Stretch;
        if(!form)
        {
            CatalogTitle.Text=Fresh?"Что добавить?":"Добавить в правило";
            ManualButton.Content=Fresh?"Вписать вручную":"Вернуться к правилу";
            PresetModes.Visibility=ShowIf(Fresh);
            PresetSearch.Clear();PresetScroll.ScrollToTop();CatalogSearch(null,null);PresetSearch.Focus();
        }
        else if(EditName.Text=="")EditName.Focus();
        else EditTargets.Focus();
        if(animate)Motion.Enter(form?FormPanel:CatalogPanel);
    }
    void ManualClick(object sender,RoutedEventArgs e)=>ShowForm(true);
    void CatalogClick(object sender,RoutedEventArgs e)=>ShowForm(false);
    void CatalogKey(object sender,System.Windows.Input.KeyEventArgs e)
    {
        if(e.Key!=System.Windows.Input.Key.Enter || PresetSearch.Text.Trim()=="")return;
        e.Handled=true;
        var first=PresetItems.Children.OfType<UniformGrid>().SelectMany(g=>g.Children.OfType<Button>()).FirstOrDefault(b=>b.IsEnabled);
        first?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    void CatalogSearch(object? sender,TextChangedEventArgs? e)
    {
        if(PresetItems==null || EditMode==null || CatalogPanel.Visibility!=Visibility.Visible)return;
        string wanted=PresetSearch.Text.Trim();
        PresetHint.Visibility=ShowIf(PresetSearch.Text=="");
        foreach(var (tab,chosen) in new[]{(SitesTab,!appCatalog),(AppsTab,appCatalog)})
        {
            tab.Foreground=chosen?Ui.Color("#DAD4FF"):Brush("Muted");
            tab.Background=chosen?Brush("Tint"):System.Windows.Media.Brushes.Transparent;
        }
        PresetItems.Children.Clear();
        if(appCatalog && running.Count==0 && !preview)
        {
            var names=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var process in Process.GetProcesses())
                using(process)try
                {
                    if(process.SessionId==0)continue;
                    string name=Rule.NormalizeApp(process.ProcessName+".exe");
                    if(!name.Equals("Moonlithe.exe",StringComparison.OrdinalIgnoreCase))names.Add(name);
                }catch(Exception ex) when(ex is InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception or NotSupportedException){}
            running=[..names];
            LoadIcons(names);
        }
        var taken=settings.Rules.Where((_,i)=>i!=editing).SelectMany(r=>r.Targets()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        void Section(string name,string note,bool direct,IEnumerable<(string Name,string Targets)> items)
        {
            var found=items.Where(i=>(i.Name+" "+i.Targets).Contains(wanted,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(found.Length==0)return;
            PresetItems.Children.Add(new TextBlock{Text=name,FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(2,PresetItems.Children.Count==0?12:20,0,note==""?8:2)});
            if(note!="")PresetItems.Children.Add(new TextBlock{Text=note,Style=(Style)FindResource("Note"),FontSize=12.5,Margin=new Thickness(2,0,0,8)});
            var grid=new UniformGrid{Columns=4,Margin=new Thickness(-3,0,-3,0)};
            foreach(var (title,targets) in found)grid.Children.Add(Offer(title,targets.Split(','),direct,taken));
            PresetItems.Children.Add(grid);
        }
        if(appCatalog)
        {
            Section("Вместе с сайтами","",false,Catalog.Groups.Where(g=>!g.Direct).SelectMany(g=>g.Items).Where(s=>s.Programs!="").Select(s=>(s.Name,s.All)));
            Section("Запущены сейчас","",false,running.Select(n=>(n,n)));
        }
        else foreach(var group in Catalog.Groups)Section(group.Name,group.Note,group.Direct,group.Items.Select(s=>(s.Name,s.Sites)));
        if(PresetItems.Children.Count>0)return;
        // Not in the catalog, but it may be an address.
        try
        {
            if(!wanted.Contains('.'))throw new InvalidDataException();
            var own=Rule.Create(wanted[..Math.Min(48,wanted.Length)],wanted,Route.Direct);
            Section("В каталоге такого нет, но адрес можно добавить","",false,[(own.Name,string.Join(',',own.Targets()))]);
        }
        catch(InvalidDataException){}
        if(PresetItems.Children.Count==0)
            PresetItems.Children.Add(new TextBlock{Text="Ничего не нашлось. Введи адрес целиком, например example.org.",Foreground=Brush("Muted"),Margin=new Thickness(2,18,0,0)});
    }

    Button Offer(string title,string[] targets,bool direct,HashSet<string> taken)
    {
        var entries=targets.Where(x=>!taken.Contains(x)).ToArray();
        var b=new Button{Content=title,Style=(Style)FindResource("Pick"),Tag=Brands.Tile(title,targets,32),IsEnabled=entries.Length!=0,
            ToolTip=entries.Length==0?"Уже в правилах":string.Join(", ",entries.Take(8))+(entries.Length>8?$" и ещё {entries.Length-8}":""),Margin=new Thickness(3)};
        ToolTipService.SetShowOnDisabled(b,true);
        b.Click+=(_,_)=>{
            bool quick=Fresh;
            if(quick)
            {
                EditName.Text=title[..Math.Min(48,title.Length)];
                if(direct)EditMode.Set(Route.Direct);
            }
            EditTargets.Text=string.Join("\r\n",EditTargets.Text.Split(['\r','\n',',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                .Concat(entries).Distinct(StringComparer.OrdinalIgnoreCase));
            if(quick)SaveClick(b,new RoutedEventArgs());
            // A refused rule stays open with the reason.
            if(Overlay.IsVisible)ShowForm(true);
        };
        return b;
    }
}
