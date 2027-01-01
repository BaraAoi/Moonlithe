using System.Windows;
using System.Windows.Media;

namespace Moonlithe;

// Scalable alpine night, painted locally and cached by WPF.
public sealed partial class Nightscape : FrameworkElement
{
    // A single, reusable vector drawing in a 100 × 100 view box.
    static readonly DrawingGroup Moon=DrawMoon();
    static DrawingGroup DrawMoon()
    {
        var moon=new DrawingGroup();
        using(var dc=moon.Open()){
            var c=Ui.Color;
            var center=new Point(50,50);
            var light=new RadialGradientBrush(c("#FFFDF3").Color,c("#CDC6FF").Color){
                Center=new Point(.29,.25),GradientOrigin=new Point(.29,.25),RadiusX=.77,RadiusY=.77
            };
            light.GradientStops.Insert(1,new GradientStop(c("#F7F1FF").Color,.54));
            dc.DrawEllipse(light,null,center,50,50);
            void Paint(string color,string path)=>dc.DrawGeometry(c(color),null,Geometry.Parse(path));

            // Soft, scalloped lunar seas and the shaded limb.
            Paint("#509F91E7","M6 38 Q9 23 23 15 C28 13 29 19 36 17 C47 13 51 24 46 30 Q44 34 38 34 C32 34 34 42 27 42 C21 42 25 52 16 53 C12 54 12 47 7 47 Q4 45 6 38Z");
            Paint("#40998DE0","M56 16 C54 10 63 10 67 15 Q69 19 75 20 C85 23 84 34 79 35 C75 36 79 42 72 43 Q65 43 64 36 C63 30 53 33 55 27 Q60 22 56 16Z");
            Paint("#36A99CE8","M10 62 C15 56 22 61 23 65 Q24 70 33 70 C42 71 38 84 30 85 C24 86 13 75 10 62Z");
            Paint("#489585DF","M77 9 A49 49 0 0 1 11 80 C46 106 108 57 77 9Z");
            Paint("#C8FFFFFF","M3 47 A47 47 0 0 1 59 4 Q14 1 3 47Z");

            void Crater(double x,double y,double rx,double ry,double angle=0)
            {
                dc.PushTransform(new RotateTransform(angle,x,y));
                dc.DrawEllipse(c("#ACFFFFFF"),null,new Point(x,y+ry*.24),rx,ry);
                dc.DrawEllipse(c("#809189D5"),null,new Point(x,y),rx,ry);
                dc.DrawEllipse(c("#70F4EFFF"),null,new Point(x+rx*.09,y+ry*.17),rx*.88,ry*.80);
                dc.Pop();
            }
            Crater(28,27,9,7,-38);
            Crater(36,13,3.8,2.4,-20);
            Crater(16,43,3.4,4.6,13);
            Crater(34,44,2.7,2.7);
            Crater(40,41,1.4,1.4);
            Crater(70,23,5.8,4.2,36);
            Crater(85,30,3,4.6,-32);
            Crater(75,63,10,8,-61);
            Crater(60,70,3.7,3.3,-25);
            Crater(26,73,5.8,4,43);
            Crater(34,63,1.9,1.9);
            dc.DrawEllipse(null,new Pen(c("#E6FFFCFF"),1.5),center,49.25,49.25);
            Paint("#FFFFFF","M14 5 Q15 15 22 16 Q15 17 14 27 Q13 17 6 16 Q13 15 14 5Z");
            Paint("#FFFFFF","M98 39 Q98 44 102 45 Q98 46 98 51 Q97 46 93 45 Q97 44 98 39Z");
        }
        moon.Freeze();
        return moon;
    }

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
        dc.PushClip(new RectangleGeometry(rect,style.Radius,style.Radius));
        if(style.Scene!=1){DrawBanner(dc,rect);dc.Pop();return;}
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
        dc.PushTransform(new TranslateTransform(x-r,y-r));
        dc.PushTransform(new ScaleTransform(r/50,r/50));
        dc.DrawDrawing(Moon);
        if(Active) dc.DrawEllipse(c("#4385EFE5"),null,new Point(50,50),50,50);
        dc.Pop();
        dc.Pop();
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
