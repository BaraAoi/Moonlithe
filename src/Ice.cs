using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Moonlithe;

// WPF versions of the Ice materials and motion from led-ui: https://github.com/LazerProOk1/led-ui
internal static class Motion
{
    internal static readonly IEasingFunction Out=Freeze(new CubicEase{EasingMode=EasingMode.EaseOut}),
        Spring=Freeze(new BackEase{Amplitude=.42,EasingMode=EasingMode.EaseOut});
    // A highlight that travels between choices. All its parts share one curve and one duration.
    internal static readonly IEasingFunction Glide=Freeze(new GlideEase{EasingMode=EasingMode.EaseIn});
    internal const int GlideTime=300;
    static EasingFunctionBase Freeze(EasingFunctionBase e){e.Freeze();return e;}
    // Follows «Эффекты анимации» in the Windows accessibility settings.
    internal static bool On=>SystemParameters.ClientAreaAnimation;

    internal static void To<T>(T target,DependencyProperty property,double value,int ms,IEasingFunction ease,bool animate=true)
        where T:DependencyObject,IAnimatable
    {
        if(animate && On)target.BeginAnimation(property,new DoubleAnimation(value,TimeSpan.FromMilliseconds(ms)){EasingFunction=ease});
        else{target.BeginAnimation(property,null);target.SetValue(property,value);}
    }
    // Changes a colour gradually. Styles share frozen brushes, so the element gets its own.
    internal static void Tint(DependencyObject target,DependencyProperty property,Brush to,bool animate=true)
    {
        var goal=((SolidColorBrush)to).Color;
        if(!animate || !On || target.GetValue(property) is not SolidColorBrush now){target.SetValue(property,to);return;}
        if(now.IsFrozen){now=new SolidColorBrush(now.Color);target.SetValue(property,now);}
        now.BeginAnimation(SolidColorBrush.ColorProperty,new ColorAnimation(goal,TimeSpan.FromMilliseconds(GlideTime)){EasingFunction=Glide});
    }
    internal static void Enter(FrameworkElement page)
    {
        if(!On || !page.IsLoaded)return;
        var shift=new TranslateTransform();page.RenderTransform=shift;
        page.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(190)));
        shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(9,0,TimeSpan.FromMilliseconds(260)){EasingFunction=Out});
    }
    // One card of a list comes up to its place, after a pause.
    internal static void Arrive(FrameworkElement card,int wait)
    {
        if(!On)return;
        var shift=new TranslateTransform();card.RenderTransform=shift;
        var pause=TimeSpan.FromMilliseconds(wait);
        card.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(260)){BeginTime=pause,FillBehavior=FillBehavior.Stop});
        shift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(12,0,TimeSpan.FromMilliseconds(420)){BeginTime=pause,EasingFunction=Out});
    }
    internal static void Pop(FrameworkElement shade,FrameworkElement dialog)
    {
        if(!On || !dialog.IsLoaded)return;
        var scale=new ScaleTransform();dialog.RenderTransform=scale;dialog.RenderTransformOrigin=new Point(.5,.5);
        shade.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(150)));
        var grow=new DoubleAnimation(.965,1,TimeSpan.FromMilliseconds(320)){EasingFunction=Spring};
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,grow);scale.BeginAnimation(ScaleTransform.ScaleYProperty,grow);
    }
}

// The spring of the led-ui highlight, a little stiffer: it starts at once and settles without a visible overshoot.
internal sealed class GlideEase : EasingFunctionBase
{
    protected override double EaseInCore(double time)
    {
        const double seconds=Motion.GlideTime/1000d,damping=17.5,swing=8.6;
        double Left(double t)=>Math.Exp(-damping*t)*(Math.Cos(swing*t)+damping/swing*Math.Sin(swing*t));
        // The rest of the spring at the end of the time is spread over the way, so the last frame does not jump.
        return 1-Left(time*seconds)+time*Left(seconds);
    }
    protected override Freezable CreateInstanceCore()=>new GlideEase();
}

// The focus outline is for the keyboard, like :focus-visible on the web. A click leaves no outline.
public static class FocusRing
{
    public static readonly DependencyProperty ShownProperty=DependencyProperty.RegisterAttached("Shown",typeof(bool),typeof(FocusRing),new PropertyMetadata(false));
    public static bool GetShown(DependencyObject o)=>(bool)o.GetValue(ShownProperty);
    public static void SetShown(DependencyObject o,bool value)=>o.SetValue(ShownProperty,value);
    internal static void Enable()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase),Keyboard.GotKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((o,e)=>{
            if(e.OriginalSource==o)SetShown((DependencyObject)o,InputManager.Current.MostRecentInputDevice is KeyboardDevice);}),true);
        EventManager.RegisterClassHandler(typeof(ButtonBase),Keyboard.LostKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((o,e)=>{
            if(e.OriginalSource==o)SetShown((DependencyObject)o,false);}),true);
    }
}

// Windows 11 rounds the corners, draws the edge and the shadow. Older versions keep the square frame.
internal static class Frame
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    internal static void Round(Window window,Border shell)=>window.SourceInitialized+=(_,_)=>{
        IntPtr handle=new System.Windows.Interop.WindowInteropHelper(window).Handle;
        int dark=1,round=2,edge=0x3C3738;
        DwmSetWindowAttribute(handle,20,ref dark,4);
        if(DwmSetWindowAttribute(handle,33,ref round,4)!=0)return;
        DwmSetWindowAttribute(handle,34,ref edge,4);
        shell.BorderThickness=new Thickness();
    };
}

// One line icon. Takes the text colour of its parent. It moves once when the pointer comes to its button or row.
public sealed class Glyph : FrameworkElement
{
    static readonly Dictionary<string,Geometry> cache=[];
    static DependencyProperty Add<T>(string name,T value)=>DependencyProperty.Register(name,typeof(T),typeof(Glyph),new FrameworkPropertyMetadata(value,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty KindProperty=Add<string?>(nameof(Kind),null),ClockProperty=Add("Clock",-1d),HoldProperty=Add("Hold",0d);
    public static readonly DependencyProperty ForegroundProperty=TextElement.ForegroundProperty.AddOwner(typeof(Glyph),
        new FrameworkPropertyMetadata(Brushes.White,FrameworkPropertyMetadataOptions.Inherits|FrameworkPropertyMetadataOptions.AffectsRender));
    // The icon of a button. Its template draws it before the text.
    public static readonly DependencyProperty OfProperty=DependencyProperty.RegisterAttached("Of",typeof(string),typeof(Glyph),new PropertyMetadata(null));
    public static string? GetOf(DependencyObject o)=>(string?)o.GetValue(OfProperty);
    public static void SetOf(DependencyObject o,string? value)=>o.SetValue(OfProperty,value);
    public string? Kind {get=>(string?)GetValue(KindProperty);set=>SetValue(KindProperty,value);}
    public Brush Foreground {get=>(Brush)GetValue(ForegroundProperty);set=>SetValue(ForegroundProperty,value);}

    // Not in the constructor: a value set there would win over the size that a template gives.
    static Glyph()
    {
        WidthProperty.OverrideMetadata(typeof(Glyph),new FrameworkPropertyMetadata(18d));
        HeightProperty.OverrideMetadata(typeof(Glyph),new FrameworkPropertyMetadata(18d));
    }
    UIElement? host;
    public Glyph()
    {
        IsHitTestVisible=false;VerticalAlignment=VerticalAlignment.Center;
        Loaded+=(_,_)=>{
            Leave();
            DependencyObject? up=this;
            while(up!=null && up is not ButtonBase)up=VisualTreeHelper.GetParent(up);
            if(up is FrameworkElement {Name:"Connect"})return;
            host=up as UIElement;
            if(host!=null){host.MouseEnter+=Enter;host.MouseLeave+=Rest;}
        };
        Unloaded+=(_,_)=>Leave();
    }
    void Leave(){if(host!=null){host.MouseEnter-=Enter;host.MouseLeave-=Rest;host=null;}}
    void Enter(object sender,MouseEventArgs e)=>Play();
    void Rest(object sender,MouseEventArgs e)=>Motion.To(this,HoldProperty,0,260,Motion.Out);
    internal void Play()
    {
        if(!Motion.On || Kind==null || !IconData.Moving.TryGetValue(Kind,out var lines))return;
        var moves=lines.SelectMany(l=>l.Moves).ToArray();
        if(moves.Any(m=>m.Held))Motion.To(this,HoldProperty,1,420,Motion.Spring);
        // A motion that has begun comes to its end first.
        if((double)GetValue(ClockProperty)>=0 || moves.All(m=>m.Held))return;
        double time=moves.Where(m=>!m.Held).Max(m=>m.Wait+m.Time);
        BeginAnimation(ClockProperty,new DoubleAnimation(0,time,TimeSpan.FromSeconds(time)){FillBehavior=FillBehavior.Stop});
    }
    protected override void OnRender(DrawingContext dc)
    {
        if(Kind==null || !IconData.Shapes.TryGetValue(Kind,out var data))return;
        double size=Math.Min(ActualWidth,ActualHeight),clock=(double)GetValue(ClockProperty),hold=(double)GetValue(HoldProperty);
        dc.PushTransform(new TranslateTransform((ActualWidth-size)/2,(ActualHeight-size)/2));
        dc.PushTransform(new ScaleTransform(size/24,size/24));
        Pen Pencil()=>new(Foreground,2){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        if((clock>=0 || hold!=0) && IconData.Moving.TryGetValue(Kind,out var lines))
        {
            // What flies away leaves through the edge of the icon.
            dc.PushClip(new RectangleGeometry(new(-1.5,-1.5,27,27)));
            foreach(var line in lines)
            {
                double drawn=1;int pushed=0;var pen=Pencil();
                foreach(var move in line.Moves.Reverse())
                {
                    dc.PushTransform(move.Place(clock,hold));dc.PushOpacity(move.Opacity(clock,hold));pushed+=2;
                    drawn*=move.Drawn(clock,hold);
                }
                if(drawn<1)
                {
                    pen.DashStyle=new DashStyle([Math.Max(.001,line.Length*drawn/2),line.Length],0);pen.DashCap=PenLineCap.Round;
                }
                if(drawn>.004)dc.DrawGeometry(null,pen,line.Shape);
                while(pushed-->0)dc.Pop();
            }
            dc.Pop();
        }
        else
        {
            if(!cache.TryGetValue(Kind,out var shape)){shape=Geometry.Parse(data);shape.Freeze();cache[Kind]=shape;}
            dc.DrawGeometry(null,Pencil(),shape);
        }
        dc.Pop();dc.Pop();
    }
}

// The face of a button: a wash under the pointer, an edge lit where the pointer is, a press that springs back.
public sealed class Surface : Decorator
{
    static DependencyProperty Add<T>(string name,T value,PropertyChangedCallback? changed=null)=>DependencyProperty.Register(name,typeof(T),typeof(Surface),
        new FrameworkPropertyMetadata(value,FrameworkPropertyMetadataOptions.AffectsRender|FrameworkPropertyMetadataOptions.AffectsMeasure,changed));
    public static readonly DependencyProperty BackgroundProperty=Add<Brush?>("Background",null),
        BorderBrushProperty=Add<Brush?>("BorderBrush",null),RadiusProperty=Add("Radius",10d),PaddingProperty=Add("Padding",new Thickness()),
        ShineProperty=Add("Shine",false),LitProperty=Add("Lit",true),
        IsHotProperty=Add("IsHot",false,(o,e)=>((Surface)o).Hot((bool)e.NewValue)),
        IsDownProperty=Add("IsDown",false,(o,e)=>((Surface)o).Down((bool)e.NewValue)),
        GlowProperty=DependencyProperty.Register("Glow",typeof(double),typeof(Surface),new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Background {get=>(Brush?)GetValue(BackgroundProperty);set=>SetValue(BackgroundProperty,value);}
    public Brush? BorderBrush {get=>(Brush?)GetValue(BorderBrushProperty);set=>SetValue(BorderBrushProperty,value);}
    public double Radius {get=>(double)GetValue(RadiusProperty);set=>SetValue(RadiusProperty,value);}
    public Thickness Padding {get=>(Thickness)GetValue(PaddingProperty);set=>SetValue(PaddingProperty,value);}
    // A light upper edge, for the main action.
    public bool Shine {get=>(bool)GetValue(ShineProperty);set=>SetValue(ShineProperty,value);}
    // An edge that follows the pointer. Off where a moving highlight already draws the edge.
    public bool Lit {get=>(bool)GetValue(LitProperty);set=>SetValue(LitProperty,value);}
    public bool IsHot {get=>(bool)GetValue(IsHotProperty);set=>SetValue(IsHotProperty,value);}
    public bool IsDown {get=>(bool)GetValue(IsDownProperty);set=>SetValue(IsDownProperty,value);}
    double Glow=>(double)GetValue(GlowProperty);
    readonly ScaleTransform scale=new();
    Point light;
    public Surface(){RenderTransform=scale;RenderTransformOrigin=new Point(.5,.5);}

    void Hot(bool on)
    {
        var owner=TemplatedParent as UIElement??this;
        owner.MouseMove-=Follow;
        if(on)owner.MouseMove+=Follow;
        if(on)light=Mouse.GetPosition(this);
        Motion.To(this,GlowProperty,on?1:0,on?120:240,Motion.Out,IsLoaded);
    }
    void Follow(object sender,MouseEventArgs e){light=e.GetPosition(this);InvalidateVisual();}
    void Down(bool on)
    {
        // Wide rows move by the same few pixels as small buttons.
        double size=on?1-Math.Min(.03,5/Math.Max(1,ActualWidth)):1;
        foreach(var axis in new[]{ScaleTransform.ScaleXProperty,ScaleTransform.ScaleYProperty})
            Motion.To(scale,axis,size,on?90:420,on?Motion.Out:Motion.Spring,IsLoaded);
    }

    Thickness Inset=>new(Padding.Left+1,Padding.Top+1,Padding.Right+1,Padding.Bottom+1);
    protected override Size MeasureOverride(Size limit)
    {
        var i=Inset;double w=i.Left+i.Right,h=i.Top+i.Bottom;
        if(Child==null)return new(w,h);
        Child.Measure(new(Math.Max(0,limit.Width-w),Math.Max(0,limit.Height-h)));
        return new(Child.DesiredSize.Width+w,Child.DesiredSize.Height+h);
    }
    protected override Size ArrangeOverride(Size size)
    {
        var i=Inset;
        Child?.Arrange(new(i.Left,i.Top,Math.Max(0,size.Width-i.Left-i.Right),Math.Max(0,size.Height-i.Top-i.Bottom)));
        return size;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight,r=Math.Min(Radius,Math.Min(w,h)/2);
        if(w<2 || h<2)return;
        var edge=new Rect(.5,.5,w-1,h-1);
        dc.DrawRoundedRectangle(Background??Brushes.Transparent,null,new Rect(0,0,w,h),r,r);
        if(Glow>0){dc.PushOpacity(Glow*.055);dc.DrawRoundedRectangle(Brushes.White,null,new Rect(0,0,w,h),r,r);dc.Pop();}
        if(BorderBrush!=null)dc.DrawRoundedRectangle(null,new Pen(BorderBrush,1),edge,r-.5,r-.5);
        if(Shine)
        {
            var top=new LinearGradientBrush(Color.FromArgb(0x4A,255,255,255),Color.FromArgb(0,255,255,255),90);
            dc.DrawRoundedRectangle(null,new Pen(top,1),edge,r-.5,r-.5);
        }
        if(Glow<=0 || !Lit)return;
        var spot=new RadialGradientBrush{MappingMode=BrushMappingMode.Absolute,Center=light,GradientOrigin=light,RadiusX=64,RadiusY=64};
        spot.GradientStops.Add(new(Color.FromArgb(0x8C,255,255,255),0));
        spot.GradientStops.Add(new(Color.FromArgb(0,255,255,255),1));
        dc.PushOpacity(Math.Min(1,Glow));
        dc.DrawRoundedRectangle(null,new Pen(spot,1),edge,r-.5,r-.5);
        dc.Pop();
    }
}

// The track of a switch. The knob stretches while pressed and springs across.
public sealed class SwitchTrack : FrameworkElement
{
    static DependencyProperty Add<T>(string name,T value,PropertyChangedCallback? changed=null)=>DependencyProperty.Register(name,typeof(T),typeof(SwitchTrack),
        new FrameworkPropertyMetadata(value,FrameworkPropertyMetadataOptions.AffectsRender,changed));
    public static readonly DependencyProperty PositionProperty=Add("Position",0d),StretchProperty=Add("Stretch",0d),
        IsOnProperty=Add("IsOn",false,(o,e)=>Motion.To((SwitchTrack)o,PositionProperty,(bool)e.NewValue?1:0,360,Motion.Spring,((SwitchTrack)o).IsLoaded)),
        IsDownProperty=Add("IsDown",false,(o,e)=>Motion.To((SwitchTrack)o,StretchProperty,(bool)e.NewValue?3:0,160,Motion.Out,((SwitchTrack)o).IsLoaded)),
        IsFocusProperty=Add("IsFocus",false);
    public bool IsOn {get=>(bool)GetValue(IsOnProperty);set=>SetValue(IsOnProperty,value);}
    public bool IsDown {get=>(bool)GetValue(IsDownProperty);set=>SetValue(IsDownProperty,value);}
    public bool IsFocus {get=>(bool)GetValue(IsFocusProperty);set=>SetValue(IsFocusProperty,value);}
    public SwitchTrack(){Width=36;Height=20;}
    static readonly Color Off=(Color)ColorConverter.ConvertFromString("#4E4D51"),Solid=(Color)ColorConverter.ConvertFromString("#7560E2");
    protected override void OnRender(DrawingContext dc)
    {
        double at=(double)GetValue(PositionProperty),wide=16+(double)GetValue(StretchProperty);
        float mix=(float)Math.Clamp(at,0,1);
        var track=Color.Add(Color.Multiply(Off,1-mix),Color.Multiply(Solid,mix));track.A=255;
        dc.DrawRoundedRectangle(new SolidColorBrush(track),null,new Rect(0,0,36,20),10,10);
        if(IsFocus)dc.DrawRoundedRectangle(null,new Pen(Ui.Color("#C9C1FF"),1.5),new Rect(-2.5,-2.5,41,25),12.5,12.5);
        double x=Math.Clamp(2+at*(32-wide),1,35-wide);
        dc.DrawRoundedRectangle(Ui.Color("#38000000"),null,new Rect(x,3,wide,16),8,8);
        dc.DrawRoundedRectangle(Brushes.White,null,new Rect(x,2,wide,16),8,8);
    }
}
