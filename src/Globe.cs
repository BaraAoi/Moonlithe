using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Moonlithe;

// A country on the globe: how many servers it has and the best ping.
internal sealed record Place(string Name,string Note,int? Ms,bool Waiting);

// The night Earth as it is seen from the Moon. It turns to the chosen country, moonlight falls on it
// and a beam stands where the server is. Closed, only the upper part is seen above the lists.
// Open, it takes the whole window: it can be turned, brought closer and clicked.
public sealed class Globe : FrameworkElement
{
    // Lon and Lat face the viewer. Top is the highest point of the disc: while the globe grows its horizon stays in place.
    readonly record struct View(double Lon,double Lat,double R,double X,double Top,double Open){internal double Y=>Top+R;}
    readonly record struct Area(double West,double East,double North,double South);
    const double Degree=Math.PI/180,MaxZoom=5;

    static DependencyProperty Animated(string name,double value)=>DependencyProperty.Register(name,typeof(double),typeof(Globe),
        new FrameworkPropertyMetadata(value,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FlightProperty=Animated("Flight",1),PulseProperty=Animated("Pulse",1),BeamProperty=Animated("Beam",1);
    double Flight=>(double)GetValue(FlightProperty);
    double Pulse=>(double)GetValue(PulseProperty);
    double Beam=>(double)GetValue(BeamProperty);

    View start;
    (double Lon,double Lat) turn,look;
    double zoom=1,fold=304,progress;
    bool near,open,pressed,dragging,slow;
    string shown="",before="",hovered="";
    Dictionary<string,Place> places=[];
    readonly float[] glow=new float[256];
    float[] halo=new float[HaloColumns*HaloRows],haloBefore=new float[HaloColumns*HaloRows];
    int version;
    readonly List<(Rect Box,string Code)> labels=[];

    internal event Action<string>? Chosen;
    internal event Action? Opening;
    internal bool IsOpen=>open;
    // The height of the part that is seen while the globe is closed.
    internal double Fold {get=>fold;set{fold=value;InvalidateVisual();}}
    // How much of the ping test is done, zero when there is none. It runs along the horizon.
    internal double Progress {get=>progress;set{if(progress==value)return;progress=value;InvalidateVisual();}}

    public Globe()
    {
        ClipToBounds=true;
        ToolTipService.SetInitialShowDelay(this,250);
    }

    // close: come closer to the country instead of showing the whole globe.
    internal void Show(Dictionary<string,Place> available,string code,bool close,bool animate)
    {
        var from=Now();
        bool moved=code!=shown || close!=near;
        places=available;
        if(moved)
        {
            before=shown;shown=code;near=close;turn=default;
            haloBefore=halo;halo=Blur(Countries.Get(code).Cell);
            if(open)Face();
        }
        Light();
        if(moved)Fly(from,animate,900,true);
        else InvalidateVisual();
    }
    // To the whole window and back.
    internal void Expand(bool wide,bool animate)
    {
        if(open==wide)return;
        var from=Now();
        open=wide;turn=default;zoom=1;Point("");
        if(wide)Face();
        Fly(from,animate,760,false);
    }
    // Buttons come closer to the chosen country while it is on the screen.
    internal void Zoom(double factor,bool animate)
    {
        var aim=Aim();var country=Countries.Get(shown);
        var (at,depth)=Project(aim,country.Latitude,country.Longitude);
        Zoom(factor,country.Cell>0 && depth>.3 && at.X>300 && at.X<ActualWidth-40 && at.Y>80 && at.Y<ActualHeight-90?at:new(aim.X,aim.Y),animate);
    }
    void Zoom(double factor,Point at,bool animate)
    {
        double next=Math.Clamp(zoom*factor,.8,MaxZoom);
        if(!open || next==zoom)return;
        var from=Now();
        // The place under the pointer stays under it.
        bool hit=Unproject(Aim(),at,out var was);
        zoom=next;
        if(hit && Unproject(Aim(),at,out var now))
        {
            look.Lon+=Math.IEEERemainder(was.Lon-now.Lon,360);look.Lat=Math.Clamp(look.Lat+was.Lat-now.Lat,-80,80);
        }
        Fly(from,animate,260,false);
    }
    // The open globe turns to the chosen country, a little from below, so that the beam is seen.
    void Face()
    {
        var country=Countries.Get(shown);
        if(country.Cell==0){look=(20,38);return;}
        var (lon,lat,size)=Middle(country);
        zoom=Math.Max(zoom,Math.Clamp(.62/(size*Degree),1,1.9));
        look=(lon,Math.Clamp(lat-13/(zoom*zoom),-70,70));
    }
    void Light()
    {
        Array.Clear(glow);
        foreach(var (code,place) in places)
            if(Countries.Get(code) is {Cell:>0} country)glow[country.Cell]=(place.Ms!=null?1:place.Waiting?.5f:.22f)+(code==hovered?.55f:0);
        version++;
    }
    void Fly(View from,bool animate,int ms,bool arrive)
    {
        start=from;version++;
        foreach(var property in new[]{FlightProperty,PulseProperty,BeamProperty})
            if(property==FlightProperty || arrive){BeginAnimation(property,null);SetValue(property,1d);}
        InvalidateVisual();
        if(!animate || !Motion.On || from.R<=0)return;
        BeginAnimation(FlightProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(ms)){EasingFunction=ms<400?Motion.Out:Motion.Glide});
        if(!arrive)return;
        // The beam rises when the country is almost in place. A few rings follow: an endless animation would keep the graphics card awake.
        SetValue(BeamProperty,0d);
        BeginAnimation(BeamProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(520)){BeginTime=TimeSpan.FromMilliseconds(ms*.42),EasingFunction=Motion.Spring});
        BeginAnimation(PulseProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(1800)){BeginTime=TimeSpan.FromMilliseconds(ms*.6),RepeatBehavior=new(3)});
    }

    static readonly Dictionary<string,Area> Areas=[];
    // The mainland and the islands next to it, without overseas territories. Every second cell of the map is enough.
    static Area Extent(Country country)
    {
        if(Areas.TryGetValue(country.Code,out var known))return known;
        const int step=2,width=Countries.Columns/step,height=Countries.Rows/step,per=Countries.PerDegree/step;
        var cells=Countries.World;
        bool Own(int x,int y)=>cells[y*step*Countries.Columns+x*step]==country.Cell;
        int cx=(int)((country.Longitude+180)*per),cy=(int)((Countries.North-country.Latitude)*per),first=-1;
        for(int r=0;r<9 && first<0;r++)
            for(int y=Math.Max(0,cy-r);y<=Math.Min(height-1,cy+r) && first<0;y++)
                for(int x=Math.Max(0,cx-r);x<=Math.Min(width-1,cx+r);x++)if(Own(x,y)){first=y*width+x;break;}
        if(first<0)return Areas[country.Code]=new(country.Longitude-1,country.Longitude+1,country.Latitude+1,country.Latitude-1);
        var seen=new bool[width*height];var queue=new Queue<int>([first]);seen[first]=true;
        int west=width,east=0,north=height,south=0;
        while(queue.TryDequeue(out int at))
        {
            int x=at%width,y=at/width;
            west=Math.Min(west,x);east=Math.Max(east,x);north=Math.Min(north,y);south=Math.Max(south,y);
            for(int j=Math.Max(0,y-3);j<=Math.Min(height-1,y+3);j++)
                for(int i=Math.Max(0,x-3);i<=Math.Min(width-1,x+3);i++)
                    if(!seen[j*width+i] && Own(i,j)){seen[j*width+i]=true;queue.Enqueue(j*width+i);}
        }
        return Areas[country.Code]=new(west/(double)per-180,(east+1)/(double)per-180,Countries.North-north/(double)per,Countries.North-(south+1)/(double)per);
    }
    // Between the capital and the middle of the country, and its size in degrees.
    static (double Lon,double Lat,double Size) Middle(Country country)
    {
        var a=Extent(country);
        double lat=(a.North+a.South)/2,size=Math.Max((a.East-a.West)*Math.Cos(lat*Degree),a.North-a.South);
        return ((country.Longitude+(a.West+a.East)/2)/2,(country.Latitude+lat)/2,size);
    }
    View Aim()
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<1 || h<1)return default;
        var country=Countries.Get(shown);
        if(open)
        {
            double middle=(54+h-72)/2,r=Math.Min((h-126)*.47,w*.335)*zoom;
            return new(look.Lon,look.Lat,r,w*.625,middle-r,1);
        }
        double top=fold*.15,focus=top+(fold-top)*.42,least=(fold-top)*.97,radius=least;
        var (lon,lat,size)=country.Cell>0?Middle(country):(22,52,60);
        if(near && country.Cell>0)radius=Math.Clamp(104/(size*Degree),least,least*1.75);
        double tilt=Math.Asin(Math.Clamp(1-(focus-top)/radius,-1,1))/Degree;
        return new(lon+turn.Lon,Math.Clamp(lat-tilt+turn.Lat,-80,80),radius,w*.69,top,0);
    }
    View Now()
    {
        var end=Aim();double t=Flight;
        if(t>=1 || start.R<=0)return end;
        double around=Math.IEEERemainder(end.Lon-start.Lon,360),far=Math.Min(1,Math.Sqrt(around*around+(end.Lat-start.Lat)*(end.Lat-start.Lat))/70);
        // Between two distant countries the globe moves away a little.
        double r=start.R*Math.Exp(Math.Log(end.R/start.R)*t)*(1-.16*far*Math.Sin(Math.PI*t));
        double Mix(double a,double b)=>a+(b-a)*t;
        return new(start.Lon+around*t,Mix(start.Lat,end.Lat),r,Mix(start.X,end.X),Mix(start.Top,end.Top),Mix(start.Open,end.Open));
    }

    // Depth is 1 in the middle of the disc, 0 on the horizon and negative behind it.
    static (Point At,double Depth) Project(View v,double lat,double lon)
    {
        double a=lat*Degree,b=(lon-v.Lon)*Degree,c=v.Lat*Degree;
        double x=Math.Cos(a)*Math.Sin(b),y=Math.Cos(c)*Math.Sin(a)-Math.Sin(c)*Math.Cos(a)*Math.Cos(b);
        return (new(v.X+v.R*x,v.Y-v.R*y),Math.Sin(c)*Math.Sin(a)+Math.Cos(c)*Math.Cos(a)*Math.Cos(b));
    }
    static bool Unproject(View v,Point p,out (double Lon,double Lat) place)
    {
        double x=(p.X-v.X)/v.R,y=(v.Y-p.Y)/v.R,left=1-x*x-y*y;
        place=default;
        if(left<=0 || v.R<=0)return false;
        double z=Math.Sqrt(left),c=v.Lat*Degree;
        place=(v.Lon+Math.Atan2(x,z*Math.Cos(c)-y*Math.Sin(c))/Degree,Math.Asin(Math.Clamp(y*Math.Cos(c)+z*Math.Sin(c),-1,1))/Degree);
        return true;
    }
    // The name of the country stays readable over the open globe.
    static double Side(double x)=>.1+.9*Night.Smooth(130,430,x);
    // Closed, the globe melts into the window: to the left there is text, below there are lists.
    double Shade(double x,double y,double wide)
    {
        double closed=Night.Smooth(.30*ActualWidth,.52*ActualWidth,x)*(1-Night.Smooth(.60*fold,.985*fold,y));
        return closed+(1-closed)*wide*Side(x);
    }

    const int HaloColumns=360,HaloRows=140;
    // A soft light around the country, one value per degree.
    static float[] Blur(int cell)
    {
        var field=new float[HaloColumns*HaloRows];
        if(cell==0)return field;
        const int step=Countries.PerDegree;
        var cells=Countries.World;
        for(int y=0;y<HaloRows;y++)
            for(int x=0;x<HaloColumns;x++)
            {
                int part=0;
                for(int j=0;j<step;j++)for(int i=0;i<step;i++)if(cells[(y*step+j)*Countries.Columns+x*step+i]==cell)part++;
                field[y*HaloColumns+x]=part/(float)(step*step);
            }
        for(int pass=0;pass<3;pass++)
        {
            var next=new float[field.Length];
            for(int y=0;y<HaloRows;y++)
                for(int x=0;x<HaloColumns;x++)
                {
                    float sum=0;
                    for(int j=-1;j<=1;j++)
                        for(int i=-1;i<=1;i++)
                            if(y+j is >=0 and <HaloRows)sum+=field[(y+j)*HaloColumns+(x+i+HaloColumns)%HaloColumns]*(i==0?2:1)*(j==0?2:1);
                    next[y*HaloColumns+x]=sum/16;
                }
            field=next;
        }
        return field;
    }

    WriteableBitmap? image;
    uint[] pixels=[];
    (View View,int Version,double Scale) painted;
    static (float R,float G,float B) Tone(string hex){var c=Ui.Color(hex).Color;return (c.R,c.G,c.B);}
    static readonly (float R,float G,float B) SeaDark=Tone("#0F0D1B"),SeaLit=Tone("#211C42"),LandDark=Tone("#1F1B38"),LandLit=Tone("#4A4190"),
        HomeDark=Tone("#51459A"),HomeLit=Tone("#9182F4"),MoonNear=Tone("#FFFFFF"),MoonFar=Tone("#B3A6FF"),Air=Tone("#A99DFF"),Haze=Tone("#8B7CF6");

    // Every pixel looks up its own place on the sphere, so coasts stay smooth at any distance.
    void Paint(View v,double scale)
    {
        double w=ActualWidth,h=v.Open>0?ActualHeight:Math.Min(ActualHeight,fold);
        int width=(int)Math.Ceiling(w*scale),height=(int)Math.Ceiling(h*scale);
        if(image?.PixelWidth!=width || image.PixelHeight!=height)
        {
            image=new WriteableBitmap(width,height,96,96,PixelFormats.Pbgra32,null);pixels=new uint[width*height];
        }
        var cells=Countries.World;const int columns=Countries.Columns,rows=Countries.Rows;
        float t=(float)Math.Min(1,Flight*1.35);
        int now=Countries.Get(shown).Cell,old=Countries.Get(before).Cell;
        bool leaving=t<1 && old!=0 && old!=now;
        float radius=(float)(v.R*scale),inverse=1/radius,cx=(float)(v.X*scale),cy=(float)(v.Y*scale),reach=1+(float)(78/v.R),real=(float)v.R;
        float sinC=(float)Math.Sin(v.Lat*Degree),cosC=(float)Math.Cos(v.Lat*Degree),lon0=(float)v.Lon;
        // A coast is as sharp as one pixel allows.
        float edge=(float)Math.Clamp(.42/(v.R*scale*Degree/Countries.PerDegree),.045,.34);
        var country=Countries.Get(shown);
        var pin=country.Cell>0?Project(v,country.Latitude,country.Longitude).At:new Point(-9999,0);
        float pinX=(float)(pin.X*scale),pinY=(float)(pin.Y*scale),spread=1/(radius*.62f);
        var fadeX=new float[width];
        var wide=new float[width];
        for(int x=0;x<width;x++){fadeX[x]=(float)Night.Smooth(.30*w,.52*w,(x+.5)/scale);wide[x]=(float)(v.Open*Side((x+.5)/scale));}
        Parallel.For(0,height,py=>{
            int line=py*width;
            float dy=(cy-py-.5f)*inverse;
            if(Math.Abs(dy)>=reach){Array.Clear(pixels,line,width);return;}
            float down=1-(float)Night.Smooth(.60*fold,.985*fold,(py+.5)/scale);
            Span<int> ids=stackalloc int[9];Span<float> wx=stackalloc float[3],wy=stackalloc float[3];
            for(int px=0;px<width;px++)
            {
                float dx=(px+.5f-cx)*inverse,far=dx*dx+dy*dy;
                float closed=fadeX[px]*down,mask=closed+(1-closed)*wide[px];
                if(far>=reach*reach || mask<=.004f){pixels[line+px]=0;continue;}
                float r=MathF.Sqrt(far),outside=(r-1)*real,cover=Math.Clamp((1-r)*radius+.5f,0,1);
                float red=0,green=0,blue=0,alpha=0;
                if(cover<1)
                {
                    float sun=Math.Clamp((dx*-.45f+dy*.75f)/r*.6f+.45f,0,1),o=Math.Max(0,outside);
                    float air=(MathF.Exp(-o/4.5f)*.62f+MathF.Exp(-o/24)*.27f)*sun*(1-o/78)*(1-cover);
                    red=Haze.R*air;green=Haze.G*air;blue=Haze.B*air;alpha=air;
                }
                var sky=(red,green,blue);
                if(cover>0)
                {
                    float z=MathF.Sqrt(Math.Max(0,1-far));
                    float lat=MathF.Asin(Math.Clamp(dy*cosC+z*sinC,-1,1))*57.29578f,lon=lon0+MathF.Atan2(dx,z*cosC-dy*sinC)*57.29578f;
                    float light=Math.Clamp(dx*-.45f+dy*.62f+z*.64f,0,1);light*=.62f+.38f*light;
                    float land=0,home=0,moon=0,gone=0,border=0;
                    float gy=((float)Countries.North-lat)*Countries.PerDegree,gx=(lon+180)*Countries.PerDegree;
                    int row=(int)MathF.Floor(gy),column=(int)MathF.Floor(gx);
                    if(row>=-1 && row<=rows)
                    {
                        // A quadratic spline over nine cells turns the steps of the map into curves.
                        float ty=gy-row,tx=gx-column;
                        wx[0]=.5f*(1-tx)*(1-tx);wx[2]=.5f*tx*tx;wx[1]=1-wx[0]-wx[2];
                        wy[0]=.5f*(1-ty)*(1-ty);wy[2]=.5f*ty*ty;wy[1]=1-wy[0]-wy[2];
                        int best=0;float most=0;
                        for(int j=0;j<3;j++)
                        {
                            int at=row+j-1;
                            if(at<0 || at>=rows)continue;
                            for(int i=0;i<3;i++)
                            {
                                int id=cells[at*columns+((column+i-1)%columns+columns)%columns];
                                if(id==0)continue;
                                float part=wx[i]*wy[j];
                                land+=part;home+=part*glow[id];
                                if(id==now)moon+=part;
                                if(leaving && id==old)gone+=part;
                                if(part>most){most=part;best=id;}
                            }
                        }
                        if(land>0)
                        {
                            float same=0;
                            for(int j=0;j<3;j++)
                            {
                                int at=row+j-1;
                                if(at<0 || at>=rows)continue;
                                for(int i=0;i<3;i++)if(cells[at*columns+((column+i-1)%columns+columns)%columns]==best)same+=wx[i]*wy[j];
                            }
                            border=Math.Clamp((land-same)/land*2.1f-.18f,0,1);
                        }
                    }
                    static float Step(float value,float soft){value=Math.Clamp((value-.5f+soft)/(2*soft),0,1);return value*value*(3-2*value);}
                    float ground=Step(land,edge),own=land>0?home/land:0,lit=Step(moon,edge)*t+(leaving?Step(gone,edge)*(1-t):0);
                    red=SeaDark.R+(SeaLit.R-SeaDark.R)*light;green=SeaDark.G+(SeaLit.G-SeaDark.G)*light;blue=SeaDark.B+(SeaLit.B-SeaDark.B)*light;
                    void Over((float R,float G,float B) dark,(float R,float G,float B) bright,float part)
                    {
                        red+=(dark.R+(bright.R-dark.R)*light-red)*part;green+=(dark.G+(bright.G-dark.G)*light-green)*part;blue+=(dark.B+(bright.B-dark.B)*light-blue)*part;
                    }
                    Over(LandDark,LandLit,ground);
                    if(own>0)Over(HomeDark,HomeLit,ground*Math.Min(1,own*.62f));
                    if(border>0 && ground>0){float cut=1-.34f*border*ground;red*=cut;green*=cut;blue*=cut;}
                    // Moonlight: brightest at the server, lilac further away.
                    if(lit>0)
                    {
                        float mx=px-pinX,my=py-pinY,away=Math.Min(1,MathF.Sqrt(mx*mx+my*my)*spread);away=MathF.Sqrt(away);
                        float shine=.80f+.20f*light;
                        red+=((MoonNear.R+(MoonFar.R-MoonNear.R)*away)*shine-red)*lit;green+=((MoonNear.G+(MoonFar.G-MoonNear.G)*away)*shine-green)*lit;
                        blue+=((MoonNear.B+(MoonFar.B-MoonNear.B)*away)*shine-blue)*lit;
                    }
                    if(now!=0 || leaving)
                    {
                        float hy=((float)Countries.North-lat)-.5f,hx=lon+179.5f;
                        int y0=(int)MathF.Floor(hy),x0=(int)MathF.Floor(hx);float fy=hy-y0,fx=hx-x0;
                        if(y0>=0 && y0<HaloRows-1)
                        {
                            int a=((x0%HaloColumns)+HaloColumns)%HaloColumns,b=(a+1)%HaloColumns,up=y0*HaloColumns,low=up+HaloColumns;
                            float Read(float[] f)=>(f[up+a]*(1-fx)+f[up+b]*fx)*(1-fy)+(f[low+a]*(1-fx)+f[low+b]*fx)*fy;
                            float soft=(Read(halo)*t+(leaving?Read(haloBefore)*(1-t):0))*.75f*(1-lit);
                            red+=Haze.R*soft;green+=Haze.G*soft;blue+=Haze.B*soft;
                        }
                    }
                    float rim=1-z;rim=rim*rim*rim*(.22f+.62f*light);
                    red+=Air.R*rim;green+=Air.G*rim;blue+=Air.B*rim;
                    if(cover<1){red=red*cover+sky.red;green=green*cover+sky.green;blue=blue*cover+sky.blue;}
                    alpha=cover+(1-cover)*alpha;
                }
                pixels[line+px]=Night.Pack(red*mask,green*mask,blue*mask,alpha*mask,px,py);
            }
        });
        image.WritePixels(new Int32Rect(0,0,width,height),pixels,width*4,0);
    }

    static Brush Frozen(Brush brush){brush.Freeze();return brush;}
    static Pen Stroke(string colour,double width){var pen=new Pen(Ui.Color(colour),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};pen.Freeze();return pen;}
    static readonly Pen Track=Stroke("#2EFFFFFF",2),Done=Stroke("#5BD08D",2.5),PillEdge=Stroke("#2BFFFFFF",1),PillChosen=Stroke("#C6BDFF",1.4),Dark=Stroke("#B2120F22",2);
    static readonly Pen Ring=Stroke("#FFFFFF",2.2);
    static readonly Brush Core=Ui.Color("#6A54E6"),Pill=Ui.Color("#EB15131F"),PillHot=Ui.Color("#F52B2645"),Ripple=Ui.Color("#8F7DFF");

    protected override void OnRender(DrawingContext dc)
    {
        double w=ActualWidth,h=ActualHeight,dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        if(w<40 || h<40)return;
        dc.DrawRectangle(Brushes.Transparent,null,new(0,0,w,h));
        var view=Now();
        double sky=fold*.8+(h-fold*.8)*view.Open;
        Night.Stars(dc,w,sky,(x,_)=>.3+.7*x/w);
        // On a slow computer the globe is a little softer while it moves.
        bool moving=Flight<1 || dragging;
        double scale=moving && slow?Math.Min(dpi,1)*.66:dpi;
        if(painted!=(view,version,scale))
        {
            var timer=Stopwatch.StartNew();
            Paint(view,scale);painted=(view,version,scale);
            if(moving && !slow && timer.ElapsedMilliseconds>13)slow=true;
        }
        if(image!=null)dc.DrawImage(image,new(0,0,image.PixelWidth/scale,image.PixelHeight/scale));
        if(progress>0)Horizon(dc,view);
        Lights(dc,view);
        Pin(dc,view);
        labels.Clear();
        if(view.Open>.35){dc.PushOpacity(Night.Smooth(.35,1,view.Open));Labels(dc,view,dpi);dc.Pop();}
    }
    static void Horizon(DrawingContext dc,View v,double part,Pen pen)
    {
        double r=v.R+6,half=Math.Min(38,230/v.R/Degree);
        Point At(double angle)=>new(v.X+r*Math.Sin(angle*Degree),v.Y-r*Math.Cos(angle*Degree));
        var arc=new StreamGeometry();
        using(var g=arc.Open()){g.BeginFigure(At(-half),false,false);g.ArcTo(At(-half+2*half*part),new(r,r),0,false,SweepDirection.Clockwise,true,true);}
        arc.Freeze();dc.DrawGeometry(null,pen,arc);
    }
    void Horizon(DrawingContext dc,View v){Horizon(dc,v,1,Track);Horizon(dc,v,Math.Clamp(progress,.01,1),Done);}
    // Lights of the cities where servers are.
    void Lights(DrawingContext dc,View v)
    {
        foreach(string code in places.Keys)
        {
            if(code==shown || Countries.Get(code) is not {Cell:>0} country)continue;
            var (at,depth)=Project(v,country.Latitude,country.Longitude);
            if(depth<.04)continue;
            double seen=Shade(at.X,at.Y,v.Open)*Math.Min(1,depth*4);
            if(seen<.02)continue;
            dc.PushOpacity(seen);
            dc.DrawEllipse(code==hovered?Brushes.White:Air_,null,at,code==hovered?3.2:2,code==hovered?3.2:2);
            dc.Pop();
        }
    }
    static readonly Brush Air_=Ui.Color("#E2DCFF");
    void Pin(DrawingContext dc,View v)
    {
        var country=Countries.Get(shown);
        if(country.Cell==0)return;
        var (at,depth)=Project(v,country.Latitude,country.Longitude);
        double seen=Shade(at.X,at.Y,v.Open)*Math.Clamp(depth*4,0,1);
        if(seen<.02)return;
        dc.PushOpacity(seen);
        // Straight up from the ground at this place.
        var up=new Vector(at.X-v.X,at.Y-v.Y)/v.R;
        double angle=Math.Atan2(up.Y,up.X)/Degree,grown=Math.Max(0,Beam);
        dc.PushTransform(new TranslateTransform(at.X,at.Y));dc.PushTransform(new RotateTransform(angle));dc.PushTransform(new ScaleTransform(Math.Max(.2,depth),1));
        for(int i=0;i<2;i++)
        {
            double wave=Pulse-i*.28;
            if(Pulse>=1 || wave<=0)continue;
            double size=5+30*Motion.Out.Ease(wave);
            dc.DrawEllipse(null,new Pen(Ripple,2.2){Brush=Ripple},new(),size,size);
        }
        dc.DrawEllipse(Core,Ring,new(),4.6,4.6);
        dc.Pop();dc.Pop();dc.Pop();
        var tip=at+up*(104*grown);
        if((tip-at).Length>3)
        {
            Brush Fade(string colour)=>Frozen(new LinearGradientBrush(Ui.Color(colour).Color,Color.FromArgb(0,255,255,255),at,tip){MappingMode=BrushMappingMode.Absolute});
            dc.DrawLine(new Pen(Fade("#4DB4A6FF"),13),at,tip);
            dc.DrawLine(new Pen(Fade("#8CC9BFFF"),6),at,tip);
            dc.DrawLine(new Pen(Fade("#FFFFFFFF"),2.4),at,tip);
        }
        dc.Pop();
    }

    readonly Dictionary<(string,Brush,double),FormattedText> texts=[];
    FormattedText Text(string text,Brush brush,double size,double dpi)
    {
        if(texts.TryGetValue((text,brush,size),out var ready))return ready;
        if(texts.Count>400)texts.Clear();
        return texts[(text,brush,size)]=new(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("Text"),FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal),size,brush,dpi);
    }
    // A flag with the name and the ping where there is room, otherwise the flag, otherwise only the light of the city.
    // Coming closer makes room for more names.
    void Labels(DrawingContext dc,View v,double dpi)
    {
        // The name of the chosen country and its ping are here.
        labels.Add((new(0,0,400,212),""));
        var order=places.Select(p=>(Code:p.Key,Place:p.Value,Country:Countries.Get(p.Key))).Where(p=>p.Country.Cell>0)
            .OrderByDescending(p=>p.Code==hovered).ThenByDescending(p=>p.Code==shown).ThenBy(p=>p.Place.Ms??int.MaxValue).ToArray();
        foreach(var (code,place,country) in order)
        {
            var (at,depth)=Project(v,country.Latitude,country.Longitude);
            if(depth<.12 || at.X<8 || at.Y<60 || at.X>ActualWidth-8 || at.Y>ActualHeight-70)continue;
            bool chosen=code==shown,hot=code==hovered;
            var ink=(Brush)FindResource("Ink");
            var name=Text(place.Name,ink,12.5,dpi);
            var time=place.Ms is int ms?Text(ms+" мс",(Brush)FindResource(Signal.Tone(ms)),12.5,dpi):null;
            double width=30+name.Width+(time==null?0:time.Width+7)+11;
            // Under the chosen place, because the beam is above it. Other labels hold their flag on the place itself.
            var box=chosen?new Rect(at.X-width/2,at.Y+13,width,28):new Rect(at.X-14,at.Y-14,width,28);
            bool Free(Rect r)=>!labels.Any(l=>l.Box.IntersectsWith(r));
            box.X=Math.Clamp(box.X,8,ActualWidth-box.Width-10);
            double x=box.X,y=box.Y;
            if(hot || chosen && Free(box) || Free(new(box.X-3,box.Y-3,box.Width+6,box.Height+6)))
            {
                dc.DrawRoundedRectangle(hot||chosen?PillHot:Pill,chosen?PillChosen:PillEdge,box,14,14);
                dc.DrawText(name,new(x+29,y+14-name.Height/2));
                if(time!=null)dc.DrawText(time,new(x+36+name.Width,y+14-time.Height/2));
                Emblem(dc,code,new(x+14,y+14),19);
                labels.Add((box,code));
            }
            else if(Free(new(at.X-10,at.Y-10,20,20)))
            {
                Emblem(dc,code,at,18);labels.Add((new(at.X-10,at.Y-10,20,20),code));
            }
        }
    }
    static void Emblem(DrawingContext dc,string code,Point middle,double size)
    {
        if(Countries.Flag(code) is not {} flag)return;
        dc.DrawEllipse(null,Dark,middle,size/2+.5,size/2+.5);
        dc.PushTransform(new MatrixTransform(size/512,0,0,size/512,middle.X-size/2,middle.Y-size/2));dc.DrawDrawing(flag);dc.Pop();
    }

    protected override Size MeasureOverride(Size limit)=>new();
    protected override void OnRenderSizeChanged(SizeChangedInfo info){base.OnRenderSizeChanged(info);InvalidateVisual();}

    string At(Point p)
    {
        foreach(var (box,code) in labels)if(code!="" && box.Contains(p))return code;
        var view=Now();
        if(Shade(p.X,p.Y,view.Open)<.3 || !Unproject(view,p,out var place))return "";
        string best="";double distance=11;
        foreach(string code in places.Keys)
        {
            if(Countries.Get(code) is not {Cell:>0} country)continue;
            var (at,depth)=Project(view,country.Latitude,country.Longitude);
            if(depth>.04 && (at-p).Length is var away && away<distance){distance=away;best=code;}
        }
        if(best!="")return best;
        int x=(int)Math.Floor((place.Lon+180)*Countries.PerDegree),y=(int)Math.Floor((Countries.North-place.Lat)*Countries.PerDegree);
        if(y is <0 or >=Countries.Rows)return "";
        int cell=Countries.World[y*Countries.Columns+(x%Countries.Columns+Countries.Columns)%Countries.Columns];
        return places.Keys.FirstOrDefault(code=>cell>0 && Countries.Get(code).Cell==cell)??"";
    }
    bool OnDisc(Point p){var view=Now();return Shade(p.X,p.Y,view.Open)>.3 && Unproject(view,p,out _);}
    void Point(string code)
    {
        if(hovered==code)return;
        hovered=code;
        ToolTip=code=="" || open?null:places[code].Name+"\n"+places[code].Note;
        Light();InvalidateVisual();
    }
    Point down,last;
    (double Lon,double Lat) speed;
    long moment;
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        down=last=e.GetPosition(this);
        if(!OnDisc(down) && At(down)=="")return;
        pressed=true;speed=default;moment=Stopwatch.GetTimestamp();CaptureMouse();e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p=e.GetPosition(this);
        if(!pressed)
        {
            string code=At(p);Point(code);
            Cursor=code!="" || !open && OnDisc(p)?Cursors.Hand:OnDisc(p)?Cursors.SizeAll:null;
            return;
        }
        if(!dragging && (p-down).Length<4)return;
        if(!dragging){dragging=true;Point("");var from=Now();BeginAnimation(FlightProperty,null);SetValue(FlightProperty,1d);Hold(from);}
        double r=Now().R,lon=-(p.X-last.X)/r/Degree/Math.Max(.35,Math.Cos(Now().Lat*Degree)),lat=(p.Y-last.Y)/r/Degree;
        double passed=Math.Max(.004,Stopwatch.GetElapsedTime(moment).TotalSeconds);moment=Stopwatch.GetTimestamp();
        speed=(speed.Lon*.6+lon/passed*.4,speed.Lat*.6+lat/passed*.4);
        last=p;Turn(lon,lat);InvalidateVisual();
    }
    // The hand stops a flight where it is.
    void Hold(View from)
    {
        var aim=Aim();
        Turn(Math.IEEERemainder(from.Lon-aim.Lon,360),from.Lat-aim.Lat);
    }
    void Turn(double lon,double lat)
    {
        if(open)look=(look.Lon+lon,Math.Clamp(look.Lat+lat,-80,80));
        else turn=(turn.Lon+lon,Math.Clamp(turn.Lat+lat,-70,70));
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if(!pressed)return;
        bool moved=dragging;var p=e.GetPosition(this);
        pressed=dragging=false;ReleaseMouseCapture();e.Handled=true;
        if(!moved)Click(p);
        else if(Stopwatch.GetElapsedTime(moment).TotalMilliseconds<60)
        {
            // It keeps turning for a moment.
            var from=Now();Turn(Math.Clamp(speed.Lon,-260,260)*.16,Math.Clamp(speed.Lat,-160,160)*.16);
            start=from;
            if(Motion.On)BeginAnimation(FlightProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(620)){EasingFunction=Motion.Out});
        }
        InvalidateVisual();
    }
    internal void Click(Point p)
    {
        string code=At(p);
        if(code!="")Chosen?.Invoke(code);
        else if(!open && OnDisc(p))Opening?.Invoke();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){base.OnLostMouseCapture(e);pressed=dragging=false;InvalidateVisual();}
    protected override void OnMouseLeave(MouseEventArgs e){base.OnMouseLeave(e);if(!pressed)Point("");}
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if(!open)return;
        Zoom(Math.Pow(1.0017,e.Delta),e.GetPosition(this),true);e.Handled=true;
    }
    // Where a country is now, for tests.
    internal Point Where(string code){var c=Countries.Get(code);return Project(Now(),c.Latitude,c.Longitude).At;}
}

// The sky around the globe.
internal static class Night
{
    static readonly (double X,double Y,double Size,double Light)[] Field=Sky();
    static (double,double,double,double)[] Sky()
    {
        var random=new Random(7);
        return Enumerable.Range(0,150).Select(_=>(random.NextDouble(),random.NextDouble(),.45+random.NextDouble()*random.NextDouble()*.9,.12+random.NextDouble()*.5)).ToArray();
    }
    // An opacity of its own would give every star a layer as large as the window.
    static readonly Brush[] Shine=Enumerable.Range(0,41).Select(i=>{var b=new SolidColorBrush(Color.FromArgb((byte)(i*255/40),255,255,255));b.Freeze();return (Brush)b;}).ToArray();
    // Stars fade towards the lower edge.
    internal static void Stars(DrawingContext dc,double w,double h,Func<double,double,double> light)
    {
        foreach(var (x,y,size,own) in Field)
        {
            double seen=own*light(x*w,y*h)*(1-Smooth(.55,1,y));
            if(seen<.03)continue;
            dc.DrawEllipse(Shine[(int)(Math.Min(1,seen)*40)],null,new(x*w,y*h),size,size);
        }
    }
    internal static double Smooth(double from,double to,double x){x=Math.Clamp((x-from)/(to-from),0,1);return x*x*(3-2*x);}

    // Dark gradients have few steps. A little noise hides the edges between them.
    static readonly float[] Noise=Grain();
    static float[] Grain(){var random=new Random(3);return Enumerable.Range(0,64*64).Select(_=>.02f+.96f*(float)random.NextDouble()).ToArray();}
    // Premultiplied. Colours are 0..255, alpha is 0..1.
    internal static uint Pack(float red,float green,float blue,float alpha,int x,int y)
    {
        float n=Noise[(y&63)<<6|x&63];
        uint a=(uint)Math.Clamp(alpha*255+n,0,255);
        uint Fit(float v)=>Math.Min(a,(uint)Math.Clamp(v+n,0,255));
        return a<<24|Fit(red)<<16|Fit(green)<<8|Fit(blue);
    }
}
