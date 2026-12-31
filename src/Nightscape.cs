using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Moonlithe;

// The alpine night above the rules. It is painted once in sheets, from the sky to the nearest pines. After that only the sheets
// move: the hills follow the pointer a little, some stars twinkle, thin mist passes. All of it stands still in the background.
public sealed class Nightscape : Canvas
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

    // One layer of the picture. The graphics card keeps it, so a movement does not paint it again.
    sealed class Sheet : FrameworkElement
    {
        internal readonly double Depth;
        internal readonly TranslateTransform Shift=new();
        internal readonly TranslateTransform Drift=new();
        internal Drawing? Picture;
        internal Sheet(double depth)
        {
            Depth=depth;IsHitTestVisible=false;
            RenderTransform=new TransformGroup{Children={Shift,Drift}};
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        }
        protected override void OnRender(DrawingContext dc){if(Picture!=null)dc.DrawDrawing(Picture);}
    }
    // How far the nearest hill moves, and how much wider than the window the hills are painted.
    const double Near=12,Spare=16;
    readonly Sheet sky=new(0),skyOn=new(0),stars=new(.06),halo=new(.14),haloOn=new(.14),disc=new(.14),tint=new(.14),tintOn=new(.14),
        far=new(.3),farOn=new(.3),cloud=new(.2),middle=new(.48),mist=new(.56),near=new(.72),front=new(1),veil=new(0);
    readonly Sheet[] twinkle=[new(.06),new(.06),new(.06)],all;
    readonly List<AnimationClock> clocks=[];
    Window? window;
    bool active,follows;
    Point goal,place;
    TimeSpan last;

    public Nightscape()
    {
        all=[sky,skyOn,stars,..twinkle,halo,haloOn,disc,tint,tintOn,cloud,far,farOn,middle,mist,near,front,veil];
        foreach(var sheet in all)Children.Add(sheet);
        cloud.Opacity=mist.Opacity=0;
        Light(false);
        Loaded+=(_,_)=>Join();
        Unloaded+=(_,_)=>Leave();
        IsVisibleChanged+=(_,_)=>Rest();
    }
    public bool Active {get=>active;set{if(active!=value){active=value;Light(IsLoaded && IsVisible);}}}
    // The scene brightens when the rules are switched on.
    void Light(bool animate)
    {
        foreach(var sheet in new[]{skyOn,haloOn,tintOn,farOn})Motion.To(sheet,OpacityProperty,active?1:0,1100,Motion.Out,animate);
        foreach(var sheet in new[]{halo,tint})Motion.To(sheet,OpacityProperty,active?0:1,1100,Motion.Out,animate);
    }

    void Join()
    {
        Leave();
        window=Window.GetWindow(this);
        if(window==null || !Motion.On)return;
        window.Activated+=State;window.Deactivated+=State;window.StateChanged+=State;
        if(Parent is UIElement hero){hero.MouseMove+=Follow;hero.MouseLeave+=Follow;}
        Begin();Rest();
    }
    void Leave()
    {
        if(window!=null){window.Activated-=State;window.Deactivated-=State;window.StateChanged-=State;}
        if(Parent is UIElement hero){hero.MouseMove-=Follow;hero.MouseLeave-=Follow;}
        window=null;
        foreach(var clock in clocks)clock.Controller?.Remove();
        clocks.Clear();
        if(follows){CompositionTarget.Rendering-=Step;follows=false;}
    }
    // For the film test, which never activates its window.
    internal bool Always {get=>always;set{always=value;Rest();}}
    bool always;
    internal void Jump(double seconds){foreach(var clock in clocks)clock.Controller?.Seek(TimeSpan.FromSeconds(seconds),TimeSeekOrigin.BeginTime);}
    void State(object? sender,EventArgs e)=>Rest();
    // Nobody looks at a window in the background, so it costs nothing there.
    void Rest()
    {
        bool run=window!=null && (window.IsActive || Always) && window.WindowState!=WindowState.Minimized && IsVisible;
        foreach(var clock in clocks)if(run)clock.Controller?.Resume();else clock.Controller?.Pause();
    }

    // Slow motion needs few frames.
    void Loop(IAnimatable target,DependencyProperty property,DoubleAnimationBase motion,double start)
    {
        motion.RepeatBehavior=RepeatBehavior.Forever;
        Timeline.SetDesiredFrameRate(motion,30);
        var clock=(AnimationClock)motion.CreateClock();
        target.ApplyAnimationClock(property,clock);
        clock.Controller?.Seek(TimeSpan.FromSeconds(start),TimeSeekOrigin.BeginTime);
        clocks.Add(clock);
    }
    static readonly IEasingFunction Sway=Soft();
    static SineEase Soft(){var e=new SineEase{EasingMode=EasingMode.EaseInOut};e.Freeze();return e;}
    static DoubleAnimation Swing(double from,double to,double seconds)=>new(from,to,TimeSpan.FromSeconds(seconds)){AutoReverse=true,EasingFunction=Sway};
    void Begin()
    {
        for(int i=0;i<twinkle.Length;i++)Loop(twinkle[i],OpacityProperty,Swing(1,.18,new[]{2.6,3.7,5.3}[i]),i*1.9);
        Loop(mist.Drift,TranslateTransform.XProperty,Swing(-26,26,17),6);
        Loop(mist,OpacityProperty,Swing(.55,1,11),4);
        Pass();
    }
    // A cloud comes, passes the moon and leaves. Then the sky is clear for a while.
    const double CloudTime=64,CloudPause=22;
    void Pass()
    {
        if(ActualWidth<1)return;
        var way=new DoubleAnimationUsingKeyFrames{Duration=TimeSpan.FromSeconds(CloudTime+CloudPause)};
        double from=ActualWidth+10,to=ActualWidth*.3-CloudWidth;
        way.KeyFrames.Add(new LinearDoubleKeyFrame(from,TimeSpan.Zero));
        way.KeyFrames.Add(new LinearDoubleKeyFrame(to,TimeSpan.FromSeconds(CloudTime)));
        Loop(cloud.Drift,TranslateTransform.XProperty,way,CloudTime*.3);
        var seen=new DoubleAnimationUsingKeyFrames{Duration=way.Duration};
        foreach(var (time,value) in new[]{(0d,0d),(8,1),(CloudTime-14,1),(CloudTime,0)})seen.KeyFrames.Add(new LinearDoubleKeyFrame(value,TimeSpan.FromSeconds(time)));
        Loop(cloud,OpacityProperty,seen,CloudTime*.3);
    }

    void Follow(object sender,MouseEventArgs e)
    {
        var hero=(FrameworkElement)sender;
        var at=e.GetPosition(hero);
        Look(hero.IsMouseOver?new(Math.Clamp(at.X/Math.Max(1,ActualWidth)*2-1,-1,1),Math.Clamp(at.Y/Math.Max(1,ActualHeight)*2-1,-1,1)):default);
    }
    // -1..1 in both directions, 0 is the picture as it is painted.
    internal void Look(Point to)
    {
        goal=to;
        if(!follows && goal!=place){follows=true;last=default;CompositionTarget.Rendering+=Step;}
    }
    void Step(object? sender,EventArgs e)
    {
        var now=((RenderingEventArgs)e).RenderingTime;
        if(now==last)return;
        double part=last==default?0:1-Math.Exp(-Math.Min(.05,(now-last).TotalSeconds)/.19);
        last=now;
        place+=(goal-place)*part;
        if((goal-place).Length<.002){place=goal;CompositionTarget.Rendering-=Step;follows=false;}
        foreach(var sheet in all)
            if(sheet.Depth>0){sheet.Shift.X=place.X*Near*sheet.Depth;sheet.Shift.Y=place.Y*Near*.3*sheet.Depth;}
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info){base.OnRenderSizeChanged(info);Paint();}
    protected override void OnDpiChanged(DpiScale before,DpiScale now){base.OnDpiChanged(before,now);Paint();}

    static Drawing Draw(Action<DrawingContext> paint)
    {
        var group=new DrawingGroup();
        using(var dc=group.Open())paint(dc);
        group.Freeze();return group;
    }
    void Put(Sheet sheet,Action<DrawingContext> paint,BitmapCache? cache)
    {
        sheet.Picture=Draw(paint);sheet.CacheMode=cache;sheet.InvalidateVisual();
    }
    void Paint()
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<1||h<1)return;
        var rect=new Rect(0,0,w,h);
        var round=new RectangleGeometry(rect,18,18);round.Freeze();Clip=round;
        var cache=new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX);cache.Freeze();
        // The hills are drawn from the same numbers as ever. What lies outside the window has its own.
        var random=new Random(9872);var outside=new Random(431);
        var c=Ui.Color;
        Color Tone(string hex)=>c(hex).Color;
        double x=w*.778,y=h*.405,r=h*.259;
        void Halo(DrawingContext dc,double radius,string inner)=>
            dc.DrawEllipse(new RadialGradientBrush(Tone(inner),Tone("#00B195FF")),null,new Point(x,y),radius,radius);
        void Sky(Sheet sheet,string low,string glow)=>Put(sheet,dc=>{
            dc.DrawRectangle(new LinearGradientBrush(Tone("#1C1C3C"),Tone(low),90),null,rect);
            dc.PushClip(new RectangleGeometry(rect));Halo(dc,200,glow);dc.Pop();},cache);
        Sky(sky,"#625189","#A09373EF");Sky(skyOn,"#427F85","#8E7FFFF2");

        var field=Enumerable.Range(0,195).Select(i=>(I:i,X:random.NextDouble()*w,Y:random.NextDouble()*h*.76,Size:random.NextDouble()*.84+.12)).ToArray();
        // The stars with rays and some of the larger ones twinkle, in three groups that never meet.
        int Group((int I,double X,double Y,double Size) s)=>s.I%27==1?s.I/27%3:s.Size>.72?s.I%3:-1;
        void Stars(Sheet sheet,int group)=>Put(sheet,dc=>{
            foreach(var s in field.Where(s=>Group(s)==group))
            {
                dc.DrawEllipse(c(s.I%3==0?"#95FBF6FF":"#57DFDEFF"),null,new Point(s.X,s.Y),s.Size,s.Size);
                if(s.I%27!=1)continue;
                var pen=new Pen(c("#A6E5DCFF"),.7);
                dc.DrawLine(pen,new Point(s.X,s.Y-3),new Point(s.X,s.Y+3));
                dc.DrawLine(pen,new Point(s.X-2,s.Y),new Point(s.X+2,s.Y));
            }},cache);
        Stars(stars,-1);
        for(int i=0;i<twinkle.Length;i++)Stars(twinkle[i],i);

        Put(halo,dc=>Halo(dc,r*2.45,"#94F2DAFF"),cache);Put(haloOn,dc=>Halo(dc,r*2.45,"#94C5FAFF"),cache);
        Put(disc,dc=>{Halo(dc,r*1.35,"#EDF7F7FF");dc.DrawEllipse(Moon.Value,new Pen(c("#90FFFFFF"),.75),new Point(x,y),r,r);},cache);
        void Tint(Sheet sheet,string low)=>Put(sheet,dc=>dc.DrawEllipse(new LinearGradientBrush(Tone("#23FFF8F2"),Tone(low),82),null,new Point(x,y),r,r),cache);
        Tint(tint,"#4DACA4F0");Tint(tintOn,"#577EDDDC");

        Drawing Ridge(double[] points,string back,string front,bool pines,out Geometry shape)
        {
            var geo=new StreamGeometry();var trees=new DrawingGroup();
            using(var dc=trees.Open())
            using(var g=geo.Open()){
                g.BeginFigure(new Point(-Spare,h+Spare),true,true);
                for(int i=-(int)Spare;i<=w+Spare;i+=2){
                    var luck=i>=0 && i<=w?random:outside;
                    double cur=Math.Clamp(i/w,0,1)*(points.Length-1);
                    int n=Math.Min((int)cur,points.Length-2);
                    var level=h*(points[n]+(points[n+1]-points[n])*(cur-n));
                    level+=Math.Sin(i*.21)*1.5+Math.Cos(i*.071)*1.7+luck.NextDouble()*2.5;
                    g.LineTo(new Point(i,level),true,false);
                    if(!pines || i%10!=0 || luck.NextDouble()<.19)continue;
                    double height=(13+luck.NextDouble()*28)*(.47+Math.Min(.83,Math.Abs(i-x)/h*.65));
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
                g.LineTo(new Point(w+Spare,h+Spare),true,false);
            }
            geo.Freeze();shape=geo;
            return Draw(dc=>{dc.DrawDrawing(trees);dc.DrawGeometry(Slope(geo,back,front),null,geo);});
        }
        // From the top of the hill to the edge of the window. Below it the colour stays.
        Brush Slope(Geometry hill,string back,string front)=>new LinearGradientBrush(Tone(back),Tone(front),new Point(0,hill.Bounds.Top),new Point(0,h)){MappingMode=BrushMappingMode.Absolute};
        Ridge([.68,.64,.59,.65,.6,.51,.63,.49,.59,.45,.56,.67,.61,.52,.62,.48,.52],"#5B5388","#3E3A70",false,out var first);
        Put(far,dc=>dc.DrawGeometry(Slope(first,"#5B5388","#3E3A70"),null,first),cache);
        Put(farOn,dc=>dc.DrawGeometry(Slope(first,"#497882","#3E3A70"),null,first),cache);
        void Hill(Sheet sheet,double[] points,string back,string front,bool pines){var drawing=Ridge(points,back,front,pines,out _);Put(sheet,dc=>dc.DrawDrawing(drawing),cache);}
        Hill(middle,[.67,.66,.54,.73,.60,.59,.54,.49,.64,.53,.67,.79,.69,.74,.60,.55,.42],"#393965","#272B48",false);
        Hill(near,[.79,.65,.61,.69,.62,.57,.55,.64,.62,.68,.77,.82,.87,.81,.76,.62,.58],"#2E3054","#28274E",true);
        Hill(front,[.84,.81,.82,.9,.72,.69,.67,.68,.74,.79,.89,.93,.97,.94,.88,.79,.7],"#1D203E","#171A30",true);

        Put(cloud,dc=>dc.DrawImage(Vapour.Value.Cloud,new(0,h*.1,CloudWidth,h*.56)),null);
        Put(mist,dc=>dc.DrawImage(Vapour.Value.Mist,new(w*.34,h*.5,w*.72,h*.42)),null);
        Put(veil,dc=>{
            var shade=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            shade.GradientStops.Add(new GradientStop(Tone("#F21A1730"),0));
            shade.GradientStops.Add(new GradientStop(Tone("#DE1C1836"),.29));
            shade.GradientStops.Add(new GradientStop(Tone("#001C1836"),.72));
            dc.DrawRectangle(shade,null,rect);},null);
        // The way of the cloud depends on the width.
        if(clocks.Count>0){foreach(var clock in clocks)clock.Controller?.Remove();clocks.Clear();Begin();Rest();}
    }

    const double CloudWidth=460;
    static readonly Lazy<(ImageSource Cloud,ImageSource Mist)> Vapour=new(()=>
        (Wisps(460,96,11,.34,(u,v)=>Bump(u,.32)*Bump(v,.3)),Wisps(560,72,29,.26,(u,v)=>Bump(u,.22)*Bump(v,.42))));
    // Soft at both ends, full in the middle.
    static double Bump(double t,double edge)=>Night.Smooth(0,edge,t)*Night.Smooth(0,edge,1-t);
    // Smooth noise in four sizes, drawn out along the horizon.
    static BitmapSource Wisps(int width,int height,int seed,double strength,Func<double,double,double> shape)
    {
        const int side=64;
        var random=new Random(seed);
        var grid=Enumerable.Range(0,side*side).Select(_=>random.NextDouble()).ToArray();
        double Value(double x,double y)
        {
            int i=(int)Math.Floor(x),j=(int)Math.Floor(y);double u=x-i,v=y-j;u=u*u*(3-2*u);v=v*v*(3-2*v);
            double At(int a,int b)=>grid[(b&side-1)*side+(a&side-1)];
            return (At(i,j)*(1-u)+At(i+1,j)*u)*(1-v)+(At(i,j+1)*(1-u)+At(i+1,j+1)*u)*v;
        }
        var pixels=new uint[width*height];
        for(int py=0;py<height;py++)
            for(int px=0;px<width;px++)
            {
                double x=px/74d,y=py/17d,sum=0,size=.5;
                // A slow wave bends the threads.
                y+=Math.Sin(px/61d)*.35+Value(x*.7+9,y*.4)*1.1;
                for(int k=0;k<4;k++,x*=2.07,y*=1.93,size*=.5)sum+=Value(x+k*17,y+k*31)*size;
                double alpha=strength*Night.Smooth(.34,.78,sum)*shape((px+.5)/width,(py+.5)/height);
                pixels[py*width+px]=Night.Pack((float)(alpha*222),(float)(alpha*212),(float)(alpha*250),(float)alpha,px,py);
            }
        var image=BitmapSource.Create(width,height,96,96,PixelFormats.Pbgra32,null,pixels,width*4);
        image.Freeze();return image;
    }
}
