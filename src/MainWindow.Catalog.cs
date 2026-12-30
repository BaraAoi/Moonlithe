using System.Windows;
using System.Windows.Controls;

namespace Moonlithe;

public partial class MainWindow
{
    internal static readonly (string Name,string Domains)[] Sites=[
        ("Ями Аниме","yummyani.me,yummy-ani.me"),
        ("Яндекс","yandex.ru,ya.ru,yastatic.net,yandex.net"),
        ("ANANTA","anantagame.com,comm.res.easebar.com,protocol.unisdk.easebar.com,cdn.bootcdn.net"),
        ("Twitch","twitch.tv,ttvnw.net,jtvnw.net,twitchcdn.net"),
        ("Reddit","reddit.com,redd.it,redditstatic.com,redditmedia.com"),
        ("Instagram","instagram.com,cdninstagram.com"),
        ("TikTok","tiktok.com,tiktokcdn.com,tiktokv.com"),
        ("X / Twitter","x.com,twitter.com,twimg.com,t.co"),
        ("Netflix","netflix.com,nflxvideo.net,nflximg.net,nflxso.net,nflxext.com"),
        ("SoundCloud","soundcloud.com,sndcdn.com"),
        ("GitHub","github.com,githubusercontent.com,githubassets.com"),
        ("Pinterest","pinterest.com,pinimg.com"),
        ("Canva","canva.com,canva.net"),
        ("Notion","notion.so,notion.site,notion-static.com"),
        ("Claude","claude.ai,anthropic.com"),
        ("Gemini","gemini.google.com"),
        ("Roblox","roblox.com,rbxcdn.com"),
        ("Shikimori","shikimori.one,shikimori.io"),
        ("AniList","anilist.co"),
        ("Crunchyroll","crunchyroll.com,vrv.co")
    ];
    internal static List<Rule> BrowserRules()=>Sites.Where(s=>s.Name is "Яндекс" or "ANANTA")
        .Select(s=>Rule.Create(s.Name,s.Domains,Route.Vpn)).ToList();

    // These optional bundles expose the domains as normal, editable rules.
    // The executable alone always remains available in the running-app list.
    internal static readonly (string Name,string Targets)[] Bundles=[
        ("Discord",Settings.Discord),
        ("Telegram","Telegram.exe,telegram.org,t.me,telegram.me"),
        ("Spotify","Spotify.exe,spotify.com,scdn.co,spotifycdn.com"),
        ("Steam","steam.exe,steamwebhelper.exe,steampowered.com,steamcommunity.com,steamstatic.com"),
        ("Roblox","RobloxPlayerBeta.exe,roblox.com,rbxcdn.com"),
        ("Notion","Notion.exe,notion.so,notion.site,notion-static.com"),
        ("WhatsApp","WhatsApp.exe,whatsapp.com,whatsapp.net"),
        ("Slack","slack.exe,slack.com,slack-edge.com,slack-imgs.com"),
        ("Epic Games","EpicGamesLauncher.exe,EpicWebHelper.exe,epicgames.com,epicgamescdn.com"),
        ("Battle.net","Battle.net.exe,battle.net,blizzard.com,blzstatic.com"),
        ("Figma","Figma.exe,figma.com,figmausercontent.com"),
        ("Zoom","Zoom.exe,zoom.us,zoomcdn.net")
    ];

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
            if(settings.AlternateDpi)throw new InvalidDataException("В настройках отключи «Использовать только ByeDPI».");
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
    List<Choice> running=[];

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
            foreach(var group in subscription.Nodes.GroupBy(Profile.NodeKey).Where(g=>g.Count()==1))
                nodes.Add(new(group.Key,group.First().Caption));
        if(rule!=null && nodes.All(n=>n.Key!=rule.ServerId))nodes.Add(new(rule.ServerId,"Сервер недоступен"));
        EditServer.ItemsSource=nodes;
        EditServer.SelectedValue=rule?.ServerId??"";
        EditStrategy.ItemsSource=Strategies.Names.Select(n=>new Choice(n,n)).Prepend(new(Strategies.Auto,"Общая стратегия")).ToArray();
        EditStrategy.SelectedValue=rule?.Strategy??Strategies.Auto;
        EditAppStrategy.ItemsSource=new Choice[]{new("standard","Обычный"),new("gentle","Мягкий")};
        EditAppStrategy.SelectedValue=rule?.GentleDpi==true?"gentle":"standard";
        appCatalog=rule is {Domains.Length:0,Apps.Length:>0};
        running.Clear();
        PresetSearch.Clear();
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
        EditHint.Text=mode==Route.Dpi?settings.AlternateDpi?"В настройках выбран только ByeDPI.":
            settings.OriginalZapret?"Включены общие списки оригинальной сборки. Стратегия задаётся в настройках.":
            "Для доменов доступен zapret. Для отдельных .exe и IP работает ByeDPI.":Ui.Hint(mode);
        CatalogSearch(null,null);
    }

    void CatalogTab(object sender,RoutedEventArgs e)
    {
        appCatalog=sender==AppsTab;
        if(appCatalog && editing<0 && EditTargets.Text=="")EditMode.Set(Route.Vpn);
        EditRouteOptions(EditMode.Value);
        PresetSearch.Clear();
        CatalogSearch(null,null);
    }

    void CatalogSearch(object? sender,TextChangedEventArgs? e)
    {
        if(PresetItems==null || EditMode==null)return;
        SitesTab.Foreground=Brush(appCatalog?"Muted":"Lilac");
        AppsTab.Foreground=Brush(appCatalog?"Lilac":"Muted");
        PresetItems.Children.Clear();
        bool instant=editing<0 && string.IsNullOrWhiteSpace(EditTargets.Text) && string.IsNullOrWhiteSpace(EditName.Text);
        CatalogHint.Text=instant?"Нажми на название, чтобы добавить в режиме «"+Ui.Label(EditMode.Value)+"».":"Нажатие добавит адреса в поле справа.";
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
            running=names.Select(n=>new Choice(n,n)).ToList();
            LoadIcons(names);
        }
        var taken=settings.Rules.Where((_,i)=>i!=editing).SelectMany(r=>r.Targets()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bundles=Bundles.Where(s=>!taken.Contains(s.Targets.Split(',')[0]))
            .Select(s=>new Choice(s.Targets,s.Name+" · с сайтами"));
        var items=appCatalog?bundles.Concat(running):Sites.Select(s=>new Choice(s.Domains,s.Name));
        foreach(var item in items.Where(i=>(i.Label+" "+i.Key).Contains(PresetSearch.Text.Trim(),StringComparison.OrdinalIgnoreCase)))
        {
            var entries=item.Key.Split(',').Where(x=>!taken.Contains(x)).ToArray();
            string title=item.Label.Replace(" · с сайтами","");
            var b=new Button{Content=item.Label,Style=(Style)FindResource("Pick"),Tag=Brands.Tile(title,item.Key.Split(','),28),ToolTip=entries.Length==0?"Уже в правилах":string.Join(", ",entries),
                Margin=new Thickness(0,0,4,2),
                IsEnabled=entries.Length!=0};
            b.Click+=(_,_)=>{
                bool quick=editing<0 && string.IsNullOrWhiteSpace(EditTargets.Text) && string.IsNullOrWhiteSpace(EditName.Text);
                if(quick)
                {
                    EditName.Text=title[..Math.Min(48,title.Length)];
                }
                EditTargets.Text=string.Join("\r\n",EditTargets.Text.Split(['\r','\n',',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
                    .Concat(entries).Distinct(StringComparer.OrdinalIgnoreCase));
                if(quick)SaveClick(b,new RoutedEventArgs());
            };
            PresetItems.Children.Add(b);
        }
        if(PresetItems.Children.Count==0)PresetItems.Children.Add(new TextBlock{Text="Совпадений нет",Foreground=Brush("Muted")});
    }
}
