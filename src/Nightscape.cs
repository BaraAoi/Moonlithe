using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Moonlithe;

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
    bool active;
    // The picture is large. It is painted again only when it changes.
    public bool Active {get=>active;set{if(active!=value){active=value;InvalidateVisual();}}}
    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<1||h<1)return;
        var rect=new Rect(0,0,w,h);
        var random=new Random(9872);
        var c=Ui.Color;
        Color Tone(string hex)=>c(hex).Color;
        dc.PushClip(new RectangleGeometry(rect,18,18));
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
        veil.GradientStops.Add(new GradientStop(Tone("#F21A1730"),0));
        veil.GradientStops.Add(new GradientStop(Tone("#DE1C1836"),.29));
        veil.GradientStops.Add(new GradientStop(Tone("#001C1836"),.72));
        dc.DrawRectangle(veil,null,rect);
        dc.Pop();
    }
}
