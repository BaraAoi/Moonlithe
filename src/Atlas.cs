using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Moonlithe;

// Four bars, like the signal of a phone.
public sealed class Signal : FrameworkElement
{
    int? ms;bool waiting=true;
    public Signal(){Width=18;Height=14;VerticalAlignment=VerticalAlignment.Center;IsHitTestVisible=false;}
    internal static string Tone(int? ms)=>ms switch {null=>"Muted",<=160=>"Mint",<=300=>"Warn",_=>"Danger"};
    internal void Show(int? value,bool pending)
    {
        if(ms==value && waiting==pending)return;
        ms=value;waiting=pending;InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        int bars=waiting?0:ms switch {null=>0,<=90=>4,<=160=>3,<=300=>2,_=>1};
        var on=(Brush)FindResource(Tone(ms));
        for(int i=0;i<4;i++)dc.DrawRoundedRectangle(i<bars?on:Ui.Color("#3F3E46"),null,new Rect(i*4.7,9-3*i,3.2,5+3*i),1.3,1.3);
    }
}

// Tiles in columns with one highlight. Tiles glide to their new places, and the highlight glides between them.
public sealed class GlideList : Grid
{
    sealed class Field(GlideList owner) : Panel
    {
        readonly Dictionary<UIElement,Point> last=[];
        double lastWidth;
        protected override Size MeasureOverride(Size limit)
        {
            double width=double.IsInfinity(limit.Width)?600:limit.Width;
            for(int i=0;i<Children.Count;i++)Children[i].Measure(owner.Place(i,width).Size);
            return new(0,Children.Count==0?0:owner.Place(Children.Count-1,width).Bottom);
        }
        protected override Size ArrangeOverride(Size size)
        {
            bool move=Motion.On && IsLoaded && Math.Abs(size.Width-lastWidth)<.5;
            lastWidth=size.Width;
            var kept=new HashSet<UIElement>();
            for(int i=0;i<Children.Count;i++)
            {
                var child=Children[i];var place=owner.Place(i,size.Width);
                child.Arrange(place);kept.Add(child);
                if(child.RenderTransform is not TranslateTransform {IsFrozen:false} shift)child.RenderTransform=shift=new();
                if(!last.TryGetValue(child,out var from))
                {
                    if(move)child.BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(220)));
                }
                else if(from!=place.TopLeft)
                {
                    foreach(var (axis,way) in new[]{(TranslateTransform.XProperty,from.X-place.X+shift.X),(TranslateTransform.YProperty,from.Y-place.Y+shift.Y)})
                        shift.BeginAnimation(axis,move?new DoubleAnimation(way,0,TimeSpan.FromMilliseconds(Motion.GlideTime)){EasingFunction=Motion.Glide}:null);
                }
                last[child]=place.TopLeft;
            }
            foreach(var gone in last.Keys.Where(x=>!kept.Contains(x)).ToArray())last.Remove(gone);
            return size;
        }
    }
    readonly Field field;
    readonly TranslateTransform shift=new();
    readonly Border thumb;
    readonly List<string> keys=[];
    string? selected;
    bool placed;

    // As many columns as fit with this width. Zero means one column.
    public double TileWidth {get;set;}
    int Columns(double width)=>TileWidth<=0?1:Math.Clamp((int)((width+Gap)/(TileWidth+Gap)),1,MaxColumns);
    public int MaxColumns {get;set;}=4;
    public double RowHeight {get;set;}=54;
    public double Gap {get;set;}=6;
    public double Radius {get=>thumb.CornerRadius.TopLeft;set=>thumb.CornerRadius=new(value);}
    internal IReadOnlyList<string> Keys=>keys;
    internal string? Selected=>selected;
    public GlideList()
    {
        VerticalAlignment=VerticalAlignment.Top;
        field=new(this);
        thumb=new(){HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,CornerRadius=new(10),BorderThickness=new(1),
            BorderBrush=Ui.Color("#B3A99DFF"),Background=Ui.Color("#4D8B7CF6"),IsHitTestVisible=false,RenderTransform=shift,Opacity=0};
        // Under the tiles: they are translucent, so flags and text keep their colours.
        Children.Add(thumb);Children.Add(field);
        SizeChanged+=(_,_)=>Mark(false);
    }
    internal FrameworkElement? Item(string key)=>keys.IndexOf(key) is >=0 and var i?(FrameworkElement)field.Children[i]:null;
    // The place whose middle is closest to this point.
    internal int Near(Point point)=>Enumerable.Range(0,keys.Count).MinBy(i=>{var p=Place(i,ActualWidth);return Math.Pow(p.X+p.Width/2-point.X,2)+Math.Pow(p.Y+p.Height/2-point.Y,2);});
    // The tile with an empty key takes a whole row.
    Rect Place(int index,double width)
    {
        bool wide=keys.Count>0 && keys[0]=="";
        if(wide && index==0)return new(0,0,width,RowHeight);
        int columns=Columns(width),slot=wide?index+columns-1:index;
        double each=Math.Max(0,(width-Gap*(columns-1))/columns);
        return new(slot%columns*(each+Gap),slot/columns*(RowHeight+Gap),each,RowHeight);
    }
    internal void Show(IReadOnlyList<(string Key,FrameworkElement View)> items,string? choice)
    {
        if(!items.Select(x=>x.Key).SequenceEqual(keys) || !items.Select(x=>(UIElement)x.View).SequenceEqual(field.Children.Cast<UIElement>()))
        {
            keys.Clear();keys.AddRange(items.Select(x=>x.Key));
            field.Children.Clear();
            foreach(var item in items)field.Children.Add(item.View);
        }
        selected=choice;
        Mark(IsLoaded);
    }
    void Mark(bool animate)
    {
        int index=selected==null?-1:keys.IndexOf(selected);
        if(index<0 || ActualWidth<1)
        {
            Motion.To(thumb,OpacityProperty,0,140,Motion.Out,animate);placed=false;return;
        }
        var place=Place(index,ActualWidth);
        thumb.Height=place.Height;
        bool glide=animate && placed;
        Motion.To(shift,TranslateTransform.XProperty,place.X,Motion.GlideTime,Motion.Glide,glide);
        Motion.To(shift,TranslateTransform.YProperty,place.Y,Motion.GlideTime,Motion.Glide,glide);
        Motion.To(thumb,WidthProperty,place.Width,Motion.GlideTime,Motion.Glide,glide);
        Motion.To(thumb,OpacityProperty,1,180,Motion.Out,animate);
        placed=true;
    }
}

// A country, a server or an automatic choice: a picture, two lines of text and the ping.
public sealed class PlaceTile : Button
{
    readonly TextBlock title=new(){FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis},
        note=new(){FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new(0,2,0,0)},
        time=new(){FontSize=13,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Right,MinWidth=48,Margin=new(0,0,8,0)};
    readonly Signal signal=new();
    readonly Glyph warning=new(){Kind="circle-alert",Width=14,Height=14,Margin=new(0,0,8,0),Visibility=Visibility.Collapsed};
    internal string Title=>title.Text;
    internal string Note=>note.Text;
    internal string Time=>time.Text;
    internal PlaceTile(FrameworkElement? picture,bool bare)
    {
        SetResourceReference(StyleProperty,bare?"RowTile":"Tile");
        note.SetResourceReference(TextBlock.ForegroundProperty,"Muted");warning.SetResourceReference(Glyph.ForegroundProperty,"Warn");
        var line=new DockPanel();
        foreach(FrameworkElement part in new FrameworkElement[]{signal,time,warning}){DockPanel.SetDock(part,Dock.Right);line.Children.Add(part);}
        if(picture!=null){picture.Margin=new(0,0,12,0);line.Children.Add(picture);}
        line.Children.Add(new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,8,0),Children={title,note}});
        Content=line;
    }
    internal static FrameworkElement Bolt(double size)
    {
        var glyph=new Glyph{Kind="zap",Width=size*.52,Height=size*.52,HorizontalAlignment=HorizontalAlignment.Center,Foreground=Brushes.White};
        return new Border{Width=size,Height=size,CornerRadius=new(size/2),VerticalAlignment=VerticalAlignment.Center,Child=glyph,
            Background=Ui.Color("#3B375B")};
    }
    internal void Show(string name,string details,int? ms,bool pending,string alert="")
    {
        title.Text=name;note.Text=details;
        string value=ms is >0?ms+" мс":pending?"":"нет ответа";
        time.Text=value;time.SetResourceReference(TextBlock.ForegroundProperty,Signal.Tone(ms));
        if(ms==null)time.FontWeight=FontWeights.Normal;else time.FontWeight=FontWeights.SemiBold;
        signal.Show(ms,pending && ms==null);
        warning.Visibility=alert==""?Visibility.Collapsed:Visibility.Visible;
        ToolTip=alert!=""?name+"\n"+alert:null;
        System.Windows.Automation.AutomationProperties.SetName(this,name+", "+details+(value==""?"":", "+value));
    }
}
