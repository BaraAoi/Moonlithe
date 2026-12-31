using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.ComponentModel;
using Microsoft.Win32;
using Forms=System.Windows.Forms;


namespace Moonlithe;

public partial class MainWindow : Window
{
    readonly Settings settings;
    readonly Session session=new();
    readonly DispatcherTimer watch=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly Forms.NotifyIcon? tray;
    readonly Forms.ToolStripMenuItem? trayToggle;
    readonly bool preview;
    bool busy,dirty,exit,closed,external;
    int networkVersion;
    int page,editing=-1;
    string? notice;
    const string StartupKey=@"Software\Microsoft\Windows\CurrentVersion\Run";

    internal MainWindow(Settings state,bool renderOnly=false,EngineStore? store=null)
    {
        settings=state;preview=renderOnly;
        engines=store??new EngineStore();telegram=new(engines.TelegramFolder);
        InitializeComponent();Frame.Round(this,Shell);
        InitSubscriptions();
        InitEngines();
        if(!preview)
        {
            Width=Math.Min(Width,SystemParameters.WorkArea.Width-8);
            Height=Math.Min(Height,SystemParameters.WorkArea.Height-8);
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("Открыть Moonlithe",null,(_,_)=>Dispatcher.InvokeAsync(Reveal));
            trayToggle=new Forms.ToolStripMenuItem("Включить правила",null,(_,_)=>Dispatcher.InvokeAsync(async ()=>{
                if(busy||editingSubscription||Overlay.IsVisible||StrategyOverlay.IsVisible)return;
                Reveal();await Toggle();
            }));
            menu.Items.Add(trayToggle);
            menu.Items.Add("Выйти",null,(_,_)=>Dispatcher.InvokeAsync(ExitApp));
            using var stream=Application.GetResourceStream(new Uri("/Moonlithe;component/Moonlithe.ico",UriKind.Relative)).Stream;
            tray=new Forms.NotifyIcon{Text=Edition.Title,Icon=new System.Drawing.Icon(stream),ContextMenuStrip=menu,Visible=true};
            tray.DoubleClick+=(_,_)=>Dispatcher.InvokeAsync(Reveal);
            external=Zapret.IsRunning();
            watch.Tick+=async (_,_)=>{
                WatchTelegram();
                if(!busy && page==2 && IsVisible)RefreshVoice();
                if(!busy && Zapret.IsRunning(session.NativePid)!=external)
                {
                    external=!external;
                    if(!external && notice==Zapret.Conflict)notice=null;
                    ClearProbe();UpdateStatus();
                }
                if(!busy && session.Active && !session.Healthy)
                {
                    Busy(true);
                    await session.Stop(); dirty=false;
                    SetNotice("Сетевой процесс остановился. Проверь компоненты и включи правила заново.");
                    tray?.ShowBalloonTip(5000,"Moonlithe","Обработка трафика остановлена.",Forms.ToolTipIcon.Warning);
                    Busy(false);
                }
            };
            watch.Start();
        }
        GlobalMode.Chosen+=mode=> {settings.Default=mode;Changed();};
        EditMode.Chosen+=EditRouteOptions;
        PresetMode.Chosen+=mode=>{EditMode.Set(mode);EditRouteOptions(mode);};
        Refresh();ShowPage(0);
    }
    Brush Brush(string name)=>(Brush)FindResource(name);
    static Visibility ShowIf(bool value)=>value?Visibility.Visible:Visibility.Collapsed;
    void Refresh()
    {
        GlobalMode.Set(settings.Default);
        RefreshStrategy();
        TrayOption.IsChecked=settings.CloseToTray;StartupOption.IsChecked=settings.StartHidden;AltOption.IsChecked=settings.AlternateDpi;
        Forget.Visibility=ShowIf(settings.Server!=null);
        if(settings.Server==null)
        {
            ServerTitle.Text="Профиль WireGuard не добавлен";
            ServerInfo.Text="Без сервера работают «Анти-DPI» и «Напрямую». Подключения с пометкой VPN без него блокируются.";
            ServerLink.Content="Подключить сервер";
        }
        else try
        {
            var cfg=Vault.Open(settings.Server);
            ServerTitle.Text=$"WireGuard   ·   {cfg.Endpoint}:{cfg.Port}";
            ServerInfo.Text=$"Профиль добавлен   ·   {string.Join(", ",cfg.Address)}\nVPN применяется только к выбранным целям, пока включены правила.";
            ServerLink.Content="WireGuard   ·   Профиль";
        }
        catch
        {
            ServerTitle.Text="Профиль недоступен";
            ServerInfo.Text="Не удалось расшифровать данные в этой учётной записи Windows. Импортируй .conf заново.";
            ServerLink.Content="Проверить сервер";
        }
        ShowSubscription();
        Prediction.Text="";CheckResult.Text="";
        BuildRows();UpdateStatus();
    }

    void UpdateStatus()
    {
        bool on=session.Active;
        bool noVpn=!HasVpn && (settings.Default==Route.Vpn||settings.Rules.Any(r=>r.Mode==Route.Vpn));
        Landscape.Active=on;
        HeroTitle.Text=busy?"Применяем настройки…":on?"Правила включены":"Правила выключены";
        StatusDot.Fill=busy?Brush("Warn"):on?Brush("Mint"):Brush("Muted");
        MiniStatus.Text=busy?"Подожди…":on?"Включено":"Выключено";
        if(tray!=null)tray.Text=Edition.Title+"  ·  "+MiniStatus.Text;
        if(trayToggle!=null) trayToggle.Text=on?"Выключить правила":"Включить правила";
        ConnectText.Text=busy?"Подожди…":on?"Выключить":"Включить";
        // The main colour invites to switch on. Switching off is a quiet button.
        Connect.Background=on?Ui.Color("#2BFFFFFF"):Brush("Solid");
        int d=settings.Rules.Count(x=>x.Mode==Route.Dpi),v=settings.Rules.Count(x=>x.Mode==Route.Vpn);
        HeroLine.ToolTip=on?session.Label:null;
        HeroLine.Text=on?(dirty?"Есть изменения, которые нужно применить":$"Активные правила     Анти-DPI  {d}     ·     VPN  {v}")
            :external?"Сеть обрабатывает внешний zapret":"Moonlithe не меняет подключение";
        NoticeText.Text=dirty ? "Изменения сохранены. Перезапусти правила, чтобы они вступили в силу." :
            notice ?? (external?(on?"Запущен ещё один zapret. Другие программы могут влиять на маршруты.":Zapret.Conflict)
                :noVpn?"Сервер не добавлен. При включении цели с режимом VPN будут заблокированы.":"");
        ApplyButton.Visibility=ShowIf(dirty);
        ApplyButton.IsEnabled=!busy;
        DismissButton.Visibility=ShowIf(!dirty && notice!=null);
        bool told=Notice.Visibility==Visibility.Visible;
        Notice.Visibility=ShowIf(NoticeText.Text.Length!=0);
        if(!told && Notice.Visibility==Visibility.Visible)Motion.Enter(Notice);
        NoticeText.Foreground=Brush((noVpn||external)&&!dirty?"Warn":"Ink");
        ServerLink.Visibility=ShowIf(page!=1);
    }
    void Busy(bool value)
    {
        if(value)ClearProbe();
        busy=value;ContentGrid.IsEnabled=!value;ServerLink.IsEnabled=!value;
        UpdateStatus();
    }
    internal void SetNotice(string? message){notice=message;UpdateStatus();}
    void Dismiss(object sender,RoutedEventArgs e)=>SetNotice(null);
    void Changed(bool effect=true)
    {
        try
        {
            if(!preview)Vault.Save(settings,Vault.DefaultPath);
            notice=null;
            if(session.Active&&effect)dirty=true;
        }
        catch(Exception ex)
        {
            Error("Не удалось сохранить настройки.\n"+ex.Message);
            try
            {
                var old=Vault.Read(Vault.DefaultPath);
                settings.Rules=old.Rules;settings.Default=old.Default;settings.Server=old.Server;
                settings.CloseToTray=old.CloseToTray;settings.AlternateDpi=old.AlternateDpi;settings.StartHidden=old.StartHidden;
                settings.DpiStrategy=old.DpiStrategy;settings.VoiceStun=old.VoiceStun;
                settings.OriginalZapret=old.OriginalZapret;
            }catch{notice="Изменения не сохранены. Проверь доступ к папке настроек.";}
        }
        Refresh();
    }
    readonly List<(Rule Rule,string Look,ModePicker Picker,TextBlock Note)> rows=[];
    void BuildRows(bool icons=false)
    {
        var term=FindBox.Text.Trim();
        FindHint.Visibility=ShowIf(term=="");
        var found=settings.Rules.Where(rule=>term.Length==0 || rule.Targets().Append(rule.Name).Any(x=>x.Contains(term,StringComparison.OrdinalIgnoreCase))).ToArray();
        string Look(Rule rule)=>rule.Name+"\n"+string.Join("\n",rule.Targets());
        // The same rules keep their rows. A new row would interrupt the highlight and lose the focus.
        if(!icons && found.Length>0 && rows.Select(r=>(r.Rule,r.Look)).SequenceEqual(found.Select(r=>(r,Look(r)))))
        {
            foreach(var row in rows){row.Picker.Set(row.Rule.Mode);row.Note.Text=ModuleLabel(row.Rule)+row.Rule.Summary;}
            return;
        }
        var known=rows.Select(r=>r.Rule).ToHashSet();bool fresh=!icons && term=="" && known.Count>0 && found.Count(r=>!known.Contains(r))==1;
        Rows.Children.Clear();rows.Clear();
        int n=0;
        foreach(var rule in found)
        {
            // Every rule is a card of its own. The whole card answers the pointer.
            var line=new Border{Style=(Style)FindResource("Card"),Padding=new Thickness(0,0,11,0),Height=58,Margin=new Thickness(0,0,10,8)};
            var dock=new DockPanel();
            var picker=new ModePicker();picker.Set(rule.Mode);
            picker.Chosen+=value=>{rule.Mode=value; Changed();};
            DockPanel.SetDock(picker,Dock.Right);dock.Children.Add(picker);
            var edit=new Button{Style=(Style)FindResource("IconButton"),ToolTip="Изменить или удалить правило",Margin=new Thickness(6,0,9,0),Opacity=.5};
            Ui.Icon(edit,"edit");System.Windows.Automation.AutomationProperties.SetName(edit,"Изменить "+rule.Name);
            edit.Click+=(_,_)=>OpenEdit(rule);
            DockPanel.SetDock(edit,Dock.Right);dock.Children.Add(edit);
            var item=new Button{Style=(Style)FindResource("RowFace"),ToolTip="Изменить   ·   "+string.Join(", ",rule.Targets().Take(8))};
            item.Click+=(_,_)=>OpenEdit(rule);
            var left=new DockPanel();
            var icon=Brands.Tile(rule.Name,rule.Targets());
            icon.Margin=new Thickness(0,0,12,0);
            left.Children.Add(icon);
            var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            labels.Children.Add(new TextBlock{Text=rule.Name,FontWeight=FontWeights.SemiBold,FontSize=14,TextTrimming=TextTrimming.CharacterEllipsis});
            var note=new TextBlock{Text=ModuleLabel(rule)+rule.Summary,Margin=new Thickness(0,2,0,0),FontWeight=FontWeights.Normal,
                FontSize=12,Foreground=Brush("Muted"),TextTrimming=TextTrimming.CharacterEllipsis};
            labels.Children.Add(note);rows.Add((rule,Look(rule),picker,note));
            left.Children.Add(labels);item.Content=left;dock.Children.Add(item);
            void Hover(bool on)
            {
                Motion.Tint(line,Border.BackgroundProperty,on?Ui.Color("#212028"):Brush("Panel"),IsLoaded);
                Motion.Tint(line,Border.BorderBrushProperty,on?Brush("Edge"):Brush("Rim"),IsLoaded);
                Motion.To(edit,OpacityProperty,on?1:.5,160,Motion.Out,IsLoaded);
            }
            line.MouseEnter+=(_,_)=>Hover(true);line.MouseLeave+=(_,_)=>Hover(false);
            line.Child=dock;Rows.Children.Add(line);
            // A rule that has just been added comes in. The others stay where they are.
            if(fresh && !known.Contains(rule))Motion.Arrive(line,0);
            n++;
        }
        if(n==0)Rows.Children.Add(new TextBlock{Text=term.Length==0?"Здесь появятся твои правила. Нажми «Добавить».":"Совпадений нет. Измени запрос или добавь правило.",
            Foreground=Brush("Muted"),HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(12,30,12,30)});
        Count.Text=term.Length==0?n.ToString():$"{n} из {settings.Rules.Count}";
    }
    void Search(object sender,TextChangedEventArgs e){if(Rows!=null)BuildRows();}
    // A wide window has room for two cards side by side.
    void ListSized(object sender,SizeChangedEventArgs e){if(Rows!=null)Rows.Columns=ListScroll.ActualWidth>=1180?2:1;}
    void ListMoved(object sender,ScrollChangedEventArgs e)
    {
        Motion.To(ListTop,OpacityProperty,ListScroll.VerticalOffset>1?1:0,160,Motion.Out,IsLoaded);
        Motion.To(ListEnd,OpacityProperty,ListScroll.VerticalOffset<ListScroll.ScrollableHeight-1?1:0,160,Motion.Out,IsLoaded);
    }
    internal void ShowPage(int index)
    {
        page=index;
        FrameworkElement[] pages=[RulesPage,ServerPage,CheckPage,SettingsPage,EnginesPage];
        Button[] nav=[NavRules,NavServer,NavCheck,NavSettings,NavEngines];
        string[] titles=["Маршруты","Сервер VPN","Проверка","Настройки","Движки"];
        bool moved=pages[page].Visibility!=Visibility.Visible;
        for(int i=0;i<pages.Length;i++)
        {
            Motion.Tint(nav[i],ForegroundProperty,i==page?Ui.Color("#DAD4FF"):Brush("Muted"),IsLoaded);
            pages[i].Visibility=ShowIf(i==page);
        }
        if(moved)Motion.Enter(pages[page]);
        int place=((System.Windows.Controls.Panel)NavRules.Parent).Children.IndexOf(nav[page]);
        Motion.To(NavShift,TranslateTransform.YProperty,place*46,Motion.GlideTime,Motion.Glide,IsLoaded);
        PageTitle.Text=titles[page];ServerLink.Visibility=ShowIf(page!=1);
        if(page==2){Predict();RefreshVoice();}
    }
    void Navigate(object sender,RoutedEventArgs e)=>ShowPage(int.Parse((string)((Button)sender).Tag));
    void AddClick(object sender,RoutedEventArgs e)=>OpenEdit(null);
    internal void OpenEdit(Rule? rule)
    {
        editing=rule==null?-1:settings.Rules.IndexOf(rule);
        EditTitle.Text=rule==null?"Новое правило":"Изменить правило";
        EditName.Text=rule?.Name??"";
        EditTargets.Text=rule==null?"":string.Join(Environment.NewLine,rule.Targets());
        EditMode.Set(rule?.Mode??Route.Dpi);
        InitCatalog(rule);
        RemoveRule.Visibility=ShowIf(editing>=0);
        Overlay.Visibility=Visibility.Visible;Motion.Pop(Overlay,RuleDialog);ShowForm(rule!=null,false);
    }
    void CancelClick(object sender,RoutedEventArgs e)=>Overlay.Visibility=Visibility.Collapsed;
    void SaveClick(object sender,RoutedEventArgs e)
    {
        try
        {
            var rule=Rule.Create(EditName.Text,EditTargets.Text,EditMode.Value);
            rule.Strategy=EditStrategy.SelectedValue as string??Strategies.Auto;
            rule.ServerId=EditServer.SelectedValue as string??"";
            rule.GentleDpi=EditAppStrategy.SelectedValue as string=="gentle";
            var temp=settings.Profile(false);
            if(editing>=0) temp.Rules[editing]=rule;else temp.Rules.Insert(0,rule);
            settings.Rules=temp.Validated().Rules;
            Overlay.Visibility=Visibility.Collapsed;
            if(editing<0){FindBox.Clear();ListScroll.ScrollToTop();}
            Changed();
        }
        catch(Exception ex){EditHint.Text=ex.Message;EditHint.Foreground=Brush("Warn");}
    }
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(editing>=0 && Confirm($"Удалить правило «{settings.Rules[editing].Name}»?"))
        {
            settings.Rules.RemoveAt(editing);Overlay.Visibility=Visibility.Collapsed;Changed();
        }
    }
    void PickApp(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Title="Выбери программу",Filter="Приложения Windows|*.exe",Multiselect=true};
        if(dlg.ShowDialog(this)!=true)return;
        EditTargets.Text=string.Join(Environment.NewLine,new[]{EditTargets.Text.Trim()}.Concat(dlg.SafeFileNames).Where(x=>x.Length>0));
    }
    async void ImportClick(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Title="Клиентский профиль WireGuard",Filter="WireGuard|*.conf"};
        if(dlg.ShowDialog(this)!=true)return;
        try
        {
            var server=VpnConfig.LoadFile(dlg.FileName);
            if(!Confirm($"Использовать сервер {server.Endpoint}:{server.Port} для правил VPN?\n\nПодключай только доверенные профили. Адреса DNS и маршруты определяет Moonlithe."))return;
            Busy(true);
            var plan=new Profile{Default=Route.Vpn,Vpn=server};
            await Task.Run(()=>Engines.Check(Routing.Build(plan,0)));
            var encrypted=Vault.Seal(server);
            if(!SelectWireGuard())return;
            settings.Server=encrypted;
            Changed();SetNotice("Профиль проверен локально. Выбери VPN в разделе «Маршруты».");
        }
        catch(Exception ex){Error("Не удалось импортировать профиль.\n"+Engines.Brief(ex.Message));}
        finally{Busy(false);}
    }
    void ForgetClick(object sender,RoutedEventArgs e)
    {
        if(session.Active){SetNotice("Сначала выключи правила, чтобы отключить сервер.");return;}
        if(Confirm("Удалить сохранённый профиль из Moonlithe? Исходный .conf и сервер останутся без изменений."))
            {settings.Server=null;Changed();}
    }
    void OpenServer(object sender,RoutedEventArgs e)
    {
        try{Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"server")){UseShellExecute=true});}
        catch(Exception ex){Error(ex.Message);}
    }
    void Predict()
    {
        try
        {
            var match=settings.Profile(false).Preview(TestDomain.Text,TestApp.Text);
            Prediction.Foreground=Brush(match.Mode==Route.Vpn&&!HasVpn?"Warn":"Mint");
            Prediction.Text=Ui.Label(match.Mode)+"   ·   "+match.Match+(match.Mode==Route.Vpn && !HasVpn?"   ·   нет сервера":"");
        }
        catch(Exception ex){Prediction.Foreground=Brush("Warn");Prediction.Text=ex.Message;}
    }
    void PreviewClick(object sender,RoutedEventArgs e)=>Predict();
    void ClearProbe()
    {
        networkVersion++;
        ServiceResult.Visibility=Visibility.Collapsed;
    }
    async void ServiceClick(object sender,RoutedEventArgs e)
    {
        int version=networkVersion;
        var source=external?"Внешний zapret":session.Active?"Moonlithe · "+session.Label:"Правила выключены";
        ServiceButton.IsEnabled=false;
        ServiceResult.Visibility=Visibility.Visible;
        ServiceResult.Foreground=Brush("Muted");
        ServiceResult.Text="Проверяю подключение…";
        try
        {
            var rtc=DiscordRtc.Read();
            var result=await ServiceProbe.Diagnostics(rtc,lifetime.Token);
            if(version!=networkVersion)return;
            RefreshVoice();
            bool ok=result.All(x=>x.Success) && rtc.Endpoint!=null && !rtc.Failed;
            ServiceResult.Foreground=Brush(ok?"Mint":"Warn");
            ServiceResult.Text=source+"   ·   "+DateTime.Now.ToString("HH:mm:ss")+"\n"+string.Join("\n",result.Select(x=>x.ToString()))+
                (rtc.Endpoint==null?"\n—  Голосовой шлюз не проверен. Сначала зайди в канал Discord.":"");
        }
        catch(Exception ex){ServiceResult.Foreground=Brush("Warn");ServiceResult.Text=Engines.Brief(ex.Message);}
        finally{ServiceButton.IsEnabled=true;}
    }
    async void CheckClick(object sender,RoutedEventArgs e)
    {
        CheckButton.IsEnabled=false;CheckResult.Text="Проверяю компоненты…";CheckResult.Foreground=Brush("Muted");
        try
        {
            var profile=settings.Profile(false);
            await SelectVpn(profile,false);
            var plan=EnginePlan.Create(profile);
            CheckResult.Text=await Task.Run(async ()=>{
                List<string> checks=[];
                if(plan.Native)
                {
                    using var files=new Zapret.Verified();
                    checks.Add("✓  Проверены файлы zapret и правила доменов");
                }
                int port=plan.Tunnel?Engines.FreePort():0;
                int gentle=plan.Tunnel?Engines.FreePort():0;
                if(plan.Tunnel)
                {
                    await Engines.Check(Routing.Build(plan.Tun,port,board:new Switchboard(),gentlePort:gentle));
                    checks.Add("✓  sing-box принял настройки маршрутов");
                }
                if(plan.Proxy)
                {
                    using var dpi=await Engines.StartProxy(port,false);
                    using var soft=await Engines.StartProxy(gentle,true);
                    checks.Add("✓  ByeDPI ответил по SOCKS5");
                }
                return checks.Count==0?"Все правила прямые. Сетевые компоненты не требуются.":string.Join("\n",checks);
            });
            CheckResult.Foreground=Brush("Mint");
        }
        catch(Exception ex){CheckResult.Foreground=Brush("Warn");CheckResult.Text=Engines.Brief(ex.Message);}
        finally{CheckButton.IsEnabled=true;}
    }
    void OptionsClick(object sender,RoutedEventArgs e)
    {
        if(sender==StartupOption && !preview)
        {
            try
            {
                using var key=Registry.CurrentUser.CreateSubKey(StartupKey,true);
                if(StartupOption.IsChecked==true)
                {
                    if(key.GetValue("Moonlithe")!=null)
                        throw new InvalidOperationException("Сначала отключи автозапуск в основной версии Moonlithe.");
                    key.SetValue(Edition.Name,$"\"{Environment.ProcessPath}\" --tray");
                }
                else key.DeleteValue(Edition.Name,false);
            }catch(Exception ex){StartupOption.IsChecked=settings.StartHidden;Error(ex.Message);return;}
        }
        settings.CloseToTray=TrayOption.IsChecked==true;
        settings.StartHidden=StartupOption.IsChecked==true;
        settings.AlternateDpi=AltOption.IsChecked==true;
        settings.VoiceStun=StunOption.IsChecked==true;
        settings.OriginalZapret=OriginalOption.IsChecked==true;
        Changed(sender==AltOption || sender==StunOption || sender==OriginalOption);
    }
    void ExportClick(object sender,RoutedEventArgs e)
    {
        var dlg=new SaveFileDialog{Filter="Правила Moonlithe|*.json",FileName="moonlithe-rules.json"};
        if(dlg.ShowDialog(this)!=true)return;
        try
        {
            if(dlg.FileName.Equals(Vault.DefaultPath,StringComparison.OrdinalIgnoreCase) ||
                dlg.FileName.Equals(Vault.StablePath,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Выбери другую папку.");
            File.WriteAllText(dlg.FileName,JsonSerializer.Serialize(new{settings.Default,settings.Rules},new JsonSerializerOptions{WriteIndented=true}));
            SetNotice("Правила экспортированы без ключей и данных сервера.");
        }catch(Exception ex){Error(ex.Message);}
    }
    void RestoreClick(object sender,RoutedEventArgs e)
    {
        var dlg=new OpenFileDialog{Filter="Правила Moonlithe|*.json"};
        if(dlg.ShowDialog(this)!=true)return;
        try
        {
            if(new FileInfo(dlg.FileName).Length>2_000_000)throw new InvalidDataException("Слишком большой файл.");
            using var doc=JsonDocument.Parse(File.ReadAllText(dlg.FileName));
            var root=doc.RootElement;
            var plan=new Profile{Rules=root.GetProperty("Rules").Deserialize<List<Rule>>()!,Default=root.GetProperty("Default").Deserialize<Route>()};
            plan.Validated();
            if(!Confirm($"Заменить текущие правила? Загружено {plan.Rules.Count}. Общий режим — {Ui.Label(plan.Default)}."))return;
            settings.Rules=plan.Rules;settings.Default=plan.Default;FindBox.Clear();Changed();
        }
        catch(Exception ex){Error("Некорректный файл правил.\n"+Engines.Brief(ex.Message));}
    }
    void ResetClick(object sender,RoutedEventArgs e)
    {
        if(!Confirm("Вернуть начальный список правил? Твои правила будут заменены, профиль сервера сохранится."))return;
        settings.Rules=Settings.Factory().Rules;settings.Default=Route.Direct;FindBox.Clear();Changed();
    }
    async Task Toggle(bool apply=false,bool resume=false)
    {
        if(busy||preview)return;
        try
        {
            var plan=settings.Profile(false);
            bool direct=!plan.Uses(Route.Vpn)&&!plan.Uses(Route.Dpi);
            bool stop=session.Active && (!apply||direct);
            if(!stop)
            {
                if(direct){SetNotice("Все маршруты уже прямые. Включать сетевое ядро не требуется.");return;}
                if(!await SelectVpn(plan,true,resume))return;
            }
            notice=null;
            Busy(true);
            if(stop)await session.Stop();
            else
            {
                notice=await ApplyWithSelection(plan);
                if(plan.Node!=null && videoWarning!=null)notice=notice==null?videoWarning:notice+"\n"+videoWarning;
            }
            external=Zapret.IsRunning(session.NativePid);
            dirty=false;
            BuildRows();
        }
        catch(Exception ex)
        {
            if(!session.Active)dirty=false;
            var reason=ex is Win32Exception {NativeErrorCode:1223} ? "Запуск отменён в окне Windows." : Engines.Brief(ex.Message);
            if(dirty)Error(reason);else notice=reason;
        }
        finally{Busy(false);}
    }
    async void ApplyClick(object sender,RoutedEventArgs e)=>await Toggle(true);
    async void ConnectClick(object sender,RoutedEventArgs e)=>await Toggle();
    void Error(string text)=>MessageBox.Show(this,text,"Moonlithe",MessageBoxButton.OK,MessageBoxImage.Warning);
    bool Confirm(string text)=>MessageBox.Show(this,text,"Moonlithe",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void KeyHandler(object sender,KeyEventArgs e)
    {
        if(StrategyOverlay.IsVisible)
        {
            if(e.Key==Key.Escape)CloseStrategies(this,e);
            return;
        }
        if(dpiCancel!=null && e.Key==Key.Escape){CancelSelection(this,e);return;}
        if(busy)return;
        if(Overlay.IsVisible)
        {
            if(e.Key==Key.Escape)CancelClick(this,e);
            if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control)SaveClick(this,e);
            return;
        }
        if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.F){ShowPage(0);FindBox.Focus();FindBox.SelectAll();}
        if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.N){ShowPage(0);OpenEdit(null);}
        if(e.Key==Key.Escape)FindBox.Clear();
    }
    public void Reveal(){Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();}
    void Minimize(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    void Maximize(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    void StateChangedHandler(object? sender,EventArgs e)
    {
        if(Shell==null)return;
        Shell.Margin=new Thickness(WindowState==WindowState.Maximized?8:0);
        Ui.Icon(MaxButton,WindowState==WindowState.Maximized?"copy":"square");
    }
    void CloseButton(object sender,RoutedEventArgs e)=>Close();
    void ExitClick(object sender,RoutedEventArgs e)=>ExitApp();
    void ExitApp(){if(!busy){exit=true;Close();}}
    async void WindowClosing(object? sender,CancelEventArgs e)
    {
        if(closed||preview)return;
        if(!exit&&settings.CloseToTray){e.Cancel=true;Hide();return;}
        if(busy){e.Cancel=true;return;}
        if(session.Active||telegram.Running)
        {
            e.Cancel=true;Busy(true);
            if(session.Active)await session.Stop();
            // The program removes its tray icon and temporary files itself, given a few seconds.
            await telegram.Stop();closed=true;
            _=Dispatcher.InvokeAsync(Close);
        }
    }
    public void Cleanup()
    {
        watch.Stop();subscriptionTimer.Stop();updateTimer.Stop();lifetime.Cancel();session.Dispose();telegram.Dispose();
        if(tray!=null){tray.Visible=false;tray.ContextMenuStrip?.Dispose();tray.Icon?.Dispose();tray.Dispose();}
    }
}
