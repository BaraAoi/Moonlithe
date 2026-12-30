using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ShapePath=System.Windows.Shapes.Path;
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
        Route.Vpn=>"Через подписку VLESS или WireGuard. Без профиля правило закроет доступ при включении.",
        _=>"Прямое соединение без VPN и Анти-DPI."};
    internal static FrameworkElement Badge(string name)
    {
        var (bg,fg,data)=name switch{
            "YouTube"=>("#F04456","#FFFFFF","M 1 1 L 13 8 L 1 15 Z"),
            "Discord"=>("#6269EA","#FFFFFF","F0 M2,5 Q5,3 8,3 L9,5 Q12,4 15,5 L16,3 Q19,3 22,5 Q25,11 25,18 L20,21 18,18 Q12,20 7,18 L5,21 0,18 Q0,10 2,5 Z M6,13 A2,2.4 0 1 1 10,13 A2,2.4 0 1 1 6,13 M15,13 A2,2.4 0 1 1 19,13 A2,2.4 0 1 1 15,13"),
            "Telegram"=>("#349FD3","#FFFFFF","M0,10 L23,1 19,22 10,15 18,6 7,13 Z"),
            "Spotify"=>("#36C97D","#101C18","M1,3 Q12,-1 23,5 L22,8 Q13,3 2,6 Z M2,9 Q12,6 21,11 L20,14 Q12,9 3,12 Z M4,15 Q12,13 19,17 L18,20 Q12,16 5,18 Z"),
            "Steam"=>("#284567","#D0EDFF","F0 M0,12 L8,15 13,7 A6,6 0 1 1 19,13 L12,19 Q9,24 5,19 L0,16 Z M15,7 A4,4 0 1 1 23,7 A4,4 0 1 1 15,7"),
            "ChatGPT"=>("#236A60","#D5FFF2","F0 M12,0 L22,6 22,18 12,24 2,18 2,6 Z M12,3 L19,7 19,17 12,21 5,17 5,7 Z M12,6 L17,9 17,15 12,18 7,15 7,9 Z"),
            _=>("#34304A","#D4C4FF","")};
        var frame=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(10),Background=Color(bg)};
        if(data!="")
            frame.Child=new ShapePath{Fill=Color(fg),Data=Geometry.Parse(data),Stretch=Stretch.Uniform,Height=name=="YouTube"?14:19,Width=name=="YouTube"?14:21,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        else frame.Child=new TextBlock{Text=System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant(),
            FontSize=15,FontWeight=FontWeights.SemiBold,Foreground=Color(fg),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        return frame;
    }
}

public sealed class ModePicker : Border
{
    readonly Dictionary<Route,Button> buttons=[];
    public Route Value {get;private set;}
    public event Action<Route>? Chosen;
    public ModePicker()
    {
        Background=Ui.Color("#10111A"); CornerRadius=new CornerRadius(10);Padding=new Thickness(3);
        VerticalAlignment=VerticalAlignment.Center;HorizontalAlignment=HorizontalAlignment.Right;
        var panel=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(Route mode in Enum.GetValues<Route>())
        {
            var b=new Button{Content=Ui.Label(mode),ToolTip=Ui.Hint(mode),Padding=new Thickness(6,3,6,3),Width=mode==Route.Vpn?62:93,
                Height=30,FontWeight=FontWeights.SemiBold,FontSize=12.5};
            b.Click+=(_,_)=>{if(Value!=mode){Set(mode);Chosen?.Invoke(mode);}};
            panel.Children.Add(b);buttons.Add(mode,b);
        }
        Child=panel;Set(Route.Direct);
    }
    public void Set(Route selected)
    {
        Value=selected;
        foreach(var (mode,b) in buttons)
        {
            var (bg,fg)=mode switch{
                Route.Vpn=>("#41365C","#D7C2FF"),
                Route.Dpi=>("#163E3B","#7CE9CB"),
                _=>("#2C3040","#E1E4F3")};
            b.Background=mode==selected?Ui.Color(bg):Brushes.Transparent;
            b.Foreground=Ui.Color(mode==selected?fg:"#969BB4");
            System.Windows.Automation.AutomationProperties.SetName(b,Ui.Label(mode)+(mode==selected?" · выбран":""));
        }
    }
}

// Scalable alpine night, painted locally and cached by WPF.
public sealed class Nightscape : FrameworkElement
{
    // Load the bundled LRO mosaic once. Keep its relief visible at small
    // sizes and match the luminous sky without a solid black backdrop.
    static readonly Lazy<ImageBrush> Moon=new(()=>{
        var image=new BitmapImage();
        image.BeginInit();
        image.UriSource=new Uri("pack://application:,,,/Moonlithe;component/MoonLro.jpg");
        image.DecodePixelWidth=384;
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.EndInit();
        var grey=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
        int width=grey.PixelWidth,height=grey.PixelHeight;
        var pixels=new byte[width*height];
        grey.CopyPixels(pixels,width,0);
        for(int i=0;i<pixels.Length;i++)
            pixels[i]=(byte)Math.Clamp(95+pixels[i]*1.17,0,255);
        var texture=BitmapSource.Create(width,height,96,96,PixelFormats.Gray8,null,pixels,width);
        var brush=new ImageBrush(texture){Viewbox=new Rect(.012,.012,.976,.976)};
        brush.Freeze();
        return brush;
    });

    public Nightscape()=>RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
    public bool Active {get;set;}
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<1||h<1)return;
        var rect=new Rect(0,0,w,h);
        var random=new Random(9872);
        var c=Ui.Color;
        Color Tone(string hex)=>c(hex).Color;
        dc.PushClip(new RectangleGeometry(rect,16,16));
        dc.DrawRectangle(new LinearGradientBrush(Tone("#1C1C3C"),Tone(Active?"#427F85":"#625189"),90),null,rect);
        double x=w*.778,y=h*.405,r=h*.259;
        void Halo(double radius,string inner)
        {
            dc.DrawEllipse(new RadialGradientBrush(Tone(inner),Tone("#00B195FF")),null,new Point(x,y),radius,radius);
        }
        Halo(200, Active?"#8E7FFFF2":"#A09373EF");
        for(int i=0;i<195;i++){
            double sx=random.NextDouble()*w,sy=random.NextDouble()*h*.76,size=random.NextDouble()*.84+.12;
            dc.DrawEllipse(c(i%3==0?"#95FBF6FF":"#57DFDEFF"),null,new Point(sx,sy),size,size);
            if(i%27==1){
                var pen=new Pen(c("#A6E5DCFF"),.7);
                dc.DrawLine(pen,new Point(sx,sy-3),new Point(sx,sy+3));
                dc.DrawLine(pen,new Point(sx-2,sy),new Point(sx+2,sy));
            }
        }
        Halo(r*2.45,Active?"#94C5FAFF":"#94F2DAFF");
        Halo(r*1.35,"#EDF7F7FF");
        dc.DrawEllipse(Moon.Value,new Pen(c("#90FFFFFF"),.75),new Point(x,y),r,r);
        var tint=new LinearGradientBrush(Tone("#23FFF8F2"),Tone(Active?"#577EDDDC":"#4DACA4F0"),82);
        dc.DrawEllipse(tint,null,new Point(x,y),r,r);
        void Ridge(double[] points, string back,string front,bool pines)
        {
            var geo=new StreamGeometry();
            using(var g=geo.Open()){
                g.BeginFigure(new Point(0,h),true,true);
                for(int i=0;i<=w;i+=2){
                    double cur=i/w*(points.Length-1);
                    int n=Math.Min((int)cur,points.Length-2);
                    var level=h*(points[n]+(points[n+1]-points[n])*(cur-n));
                    level+=Math.Sin(i*.21)*1.5+Math.Cos(i*.071)*1.7+random.NextDouble()*2.5;
                    g.LineTo(new Point(i,level),true,false);
                    if(!pines || i%10!=0 || random.NextDouble()<.19)continue;
                    double height=(13+random.NextDouble()*28)*(.47+Math.Min(.83,Math.Abs(i-x)/h*.65));
                    var tree=new StreamGeometry();
                    using(var branch=tree.Open()){
                        for(int row=0;row<5;row++){
                            double top=level-height*(1-row*.165),span=height*(.072+.035*row);
                            branch.BeginFigure(new Point(i,top),true,true);
                            branch.LineTo(new Point(i-span,top+height*.31),true,false);
                            branch.LineTo(new Point(i,top+height*.25),true,false);
                            branch.LineTo(new Point(i+span,top+height*.31),true,false);
                        }
                        tree.FillRule=FillRule.Nonzero;
                    }
                    dc.DrawGeometry(c(back),null,tree);
                    dc.DrawLine(new Pen(c(back),1.2),new Point(i,level-height*.53),new Point(i,level+4));
                }
                g.LineTo(new Point(w+3,h),true,false);
            }
            geo.Freeze();dc.DrawGeometry(new LinearGradientBrush(Tone(back),Tone(front),90),null,geo);
        }
        Ridge([.68,.64,.59,.65,.6,.51,.63,.49,.59,.45,.56,.67,.61,.52,.62,.48,.52],Active?"#497882":"#5B5388","#3E3A70",false);
        Ridge([.67,.66,.54,.73,.60,.59,.54,.49,.64,.53,.67,.79,.69,.74,.60,.55,.42],"#393965","#272B48",false);
        Ridge([.79,.65,.61,.69,.62,.57,.55,.64,.62,.68,.77,.82,.87,.81,.76,.62,.58],"#2E3054","#28274E",true);
        Ridge([.84,.81,.82,.9,.72,.69,.67,.68,.74,.79,.89,.93,.97,.94,.88,.79,.7],"#1D203E","#171A30",true);
        var veil=new LinearGradientBrush();
        veil.StartPoint=new Point(0,0);veil.EndPoint=new Point(1,0);
        veil.GradientStops.Add(new GradientStop(Tone("#FC24213F"),0));
        veil.GradientStops.Add(new GradientStop(Tone("#EE262142"),.29));
        veil.GradientStops.Add(new GradientStop(Tone("#00262142"),.72));
        dc.DrawRectangle(veil,null,rect);
        dc.Pop();
    }
}
