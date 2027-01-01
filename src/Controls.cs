using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Moonlithe;

internal static class Ui
{
    internal static SolidColorBrush Color(string hex)
    {
        var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));b.Freeze();return b;
    }
    internal static string Label(Route mode)=>mode switch {Route.Dpi=>"Анти-DPI",Route.Vpn=>"VPN",_=>"Напрямую"};
    internal static string Hint(Route mode)=>mode switch {
        Route.Dpi=>"Локальная обработка без смены IP. Для голоса Discord оставь в правиле Discord.exe и discord.com.",
        Route.Vpn=>"Через подписку или WireGuard. Без профиля правило закроет доступ при включении.",
        _=>"Прямое соединение без VPN и Анти-DPI."};
    internal static void Icon(DependencyObject button,string? name)=>Glyph.SetOf(button,name);
    // 1 стратегия, 2 стратегии, 5 стратегий.
    internal static string Count(int n,string one,string few,string many)=>n+" "+
        (n%100 is >10 and <15?many:(n%10) switch{1=>one,2 or 3 or 4=>few,_=>many});
}

public sealed class ModePicker : Border
{
    readonly Dictionary<Route,Button> buttons=[];
    readonly Border thumb=new(){CornerRadius=new CornerRadius(8),HorizontalAlignment=HorizontalAlignment.Left,BorderThickness=new Thickness(1),BorderBrush=Ui.Color("#1FFFFFFF")};
    readonly TranslateTransform shift=new();
    public Route Value {get;private set;}
    public event Action<Route>? Chosen;
    public ModePicker()
    {
        Background=Ui.Color("#0F0E14");BorderBrush=Ui.Color("#17FFFFFF");BorderThickness=new Thickness(1);
        CornerRadius=new CornerRadius(11);Padding=new Thickness(2);
        VerticalAlignment=VerticalAlignment.Center;HorizontalAlignment=HorizontalAlignment.Right;
        var panel=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(Route mode in Enum.GetValues<Route>())
        {
            var b=new Button{Content=Ui.Label(mode),ToolTip=Ui.Hint(mode),Width=mode==Route.Vpn?62:93,Style=(Style)Application.Current.FindResource("Segment")};
            b.Click+=(_,_)=>{if(Value!=mode){Set(mode);Chosen?.Invoke(mode);}};
            b.MouseEnter+=(_,_)=>Paint(mode);b.MouseLeave+=(_,_)=>Paint(mode);
            panel.Children.Add(b);buttons.Add(mode,b);
        }
        thumb.RenderTransform=shift;
        var grid=new Grid();grid.Children.Add(thumb);grid.Children.Add(panel);
        Child=grid;Show(false);
    }
    static (string Back,string Text) Look(Route mode)=>mode switch{
        Route.Vpn=>("#3B375B","#CFC8FF"),
        Route.Dpi=>("#1D3A2C","#7BE3A6"),
        _=>("#323138","#F5F5F7")};
    void Paint(Route mode)
    {
        var b=buttons[mode];
        Motion.Tint(b,Button.ForegroundProperty,Ui.Color(mode==Value?Look(mode).Text:b.IsMouseOver?"#F5F5F7":"#A3A2A5"),IsLoaded);
    }
    // Place, width and colours change together, so nothing at the new place lights up before the highlight gets there.
    void Show(bool animate)
    {
        double left=buttons.TakeWhile(x=>x.Key!=Value).Sum(x=>x.Value.Width);
        Motion.To(shift,TranslateTransform.XProperty,left,Motion.GlideTime,Motion.Glide,animate);
        Motion.To(thumb,WidthProperty,buttons[Value].Width,Motion.GlideTime,Motion.Glide,animate);
        Motion.Tint(thumb,BackgroundProperty,Ui.Color(Look(Value).Back),animate);
        foreach(var (mode,b) in buttons)
        {
            Paint(mode);
            System.Windows.Automation.AutomationProperties.SetName(b,Ui.Label(mode)+(mode==Value?" · выбран":""));
        }
    }
    internal void Set(Route selected)
    {
        if(Value==selected)return;
        Value=selected;Show(IsLoaded);
    }
}

// A row of a list: icon, name, one line about it, the mode. Rules and connections look the same.
public sealed class RuleRow : Border
{
    internal readonly ModePicker Picker=new();
    internal readonly TextBlock Title=new(){FontWeight=FontWeights.SemiBold,FontSize=14,TextTrimming=TextTrimming.CharacterEllipsis},
        Note=new(){Margin=new Thickness(0,2,0,0),FontWeight=FontWeights.Normal,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
    internal readonly Button Edit=new(){ToolTip="Изменить или удалить правило",Margin=new Thickness(9,0,1,0)},
        Face=new(){Padding=new Thickness(7,0,8,0),Margin=new Thickness(0,4,8,4),HorizontalContentAlignment=HorizontalAlignment.Stretch};
    internal event Action? Open;
    // A line separates a row from the one above it.
    internal bool First {set=>BorderThickness=new Thickness(0,value?0:1,0,0);}
    internal RuleRow(string name,IEnumerable<string> targets)
    {
        object Find(string key)=>Application.Current.FindResource(key);
        BorderBrush=(Brush)Find("Rim");Padding=new Thickness(2,0,2,0);First=false;
        Edit.Style=(Style)Find("IconButton");Face.Style=(Style)Find("Ghost");Face.Foreground=(Brush)Find("Ink");Note.Foreground=(Brush)Find("Muted");
        Title.Text=name;Ui.Icon(Edit,"edit");System.Windows.Automation.AutomationProperties.SetName(Edit,"Изменить "+name);
        Edit.Click+=(_,_)=>Open?.Invoke();Face.Click+=(_,_)=>Open?.Invoke();
        var icon=Brands.Tile(name,targets);icon.Margin=new Thickness(0,0,12,0);
        var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center};labels.Children.Add(Title);labels.Children.Add(Note);
        var left=new DockPanel();left.Children.Add(icon);left.Children.Add(labels);Face.Content=left;
        var dock=new DockPanel();
        DockPanel.SetDock(Edit,Dock.Right);DockPanel.SetDock(Picker,Dock.Right);
        dock.Children.Add(Edit);dock.Children.Add(Picker);dock.Children.Add(Face);
        Child=dock;
    }
}
