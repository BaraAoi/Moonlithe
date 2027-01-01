using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using D=System.Drawing;
using I=System.Drawing.Imaging;

namespace Moonlithe;

// Keep one decoded surface. GDI+ composites partial GIF frames and handles disposal.
internal sealed class BannerMedia : IDisposable
{
    internal const int Limit=24*1024*1024;
    readonly MemoryStream stream;
    readonly D.Image source;
    readonly D.Bitmap surface;
    readonly D.Graphics graphics;
    readonly byte[]? delays;
    readonly int count;
    int index;
    internal WriteableBitmap Image {get;}
    internal bool Animated=>count>1;
    internal int Delay=>delays!=null && delays.Length>=(index+1)*4 ?
        Math.Clamp(BitConverter.ToInt32(delays,index*4),4,6000)*10:100;
    internal BannerMedia(byte[] bytes)
    {
        if(bytes.Length>Limit)throw new InvalidDataException("Выбери файл до 24 МБ.");
        stream=new MemoryStream(bytes,false);
        try{
            source=D.Image.FromStream(stream,false,false);
            var id=source.RawFormat.Guid;
            if(id!=I.ImageFormat.Png.Guid && id!=I.ImageFormat.Jpeg.Guid &&
               id!=I.ImageFormat.Gif.Guid && id!=I.ImageFormat.Bmp.Guid)throw new InvalidDataException("Выбери PNG, JPEG, BMP или GIF.");
            int w=source.Width,h=source.Height;
            count=id==I.ImageFormat.Gif.Guid?source.GetFrameCount(I.FrameDimension.Time):1;
            if(w>10000||h>10000||(long)w*h>20000000||count>1000||Animated&&(long)w*h>4200000)
                throw new InvalidDataException("Максимум 20 Мп для фото или 4 Мп и 1000 кадров для GIF.");
            if(Animated && source.PropertyIdList.Contains(0x5100))delays=source.GetPropertyItem(0x5100)?.Value;
            double scale=Math.Min(1,Math.Min(2560d/w,1440d/h));
            w=Math.Max(1,(int)(w*scale));h=Math.Max(1,(int)(h*scale));
            surface=new D.Bitmap(w,h,I.PixelFormat.Format32bppPArgb);
            graphics=D.Graphics.FromImage(surface);
            graphics.CompositingMode=D.Drawing2D.CompositingMode.SourceCopy;
            Image=new WriteableBitmap(w,h,96,96,PixelFormats.Pbgra32,null);
            Draw(0);
        }catch{Dispose();throw;}
    }
    internal void Next()=>Draw((index+1)%count);
    internal void Reset(){if(index!=0)Draw(0);}
    void Draw(int frame)
    {
        index=frame;
        if(Animated)source.SelectActiveFrame(I.FrameDimension.Time,index);
        int w=surface.Width,h=surface.Height;
        graphics.DrawImage(source,0,0,w,h);
        var data=surface.LockBits(new D.Rectangle(0,0,w,h),I.ImageLockMode.ReadOnly,I.PixelFormat.Format32bppPArgb);
        try{Image.WritePixels(new Int32Rect(0,0,w,h),data.Scan0,data.Stride*h,data.Stride);}
        finally{surface.UnlockBits(data);}
    }
    public void Dispose(){graphics?.Dispose();surface?.Dispose();source?.Dispose();stream.Dispose();}
}

public sealed partial class Nightscape
{
    static readonly Lazy<BitmapImage> Forest=new(()=>{
        var b=new BitmapImage(new Uri("pack://application:,,,/Moonlithe;component/Forest.png"));
        b.Freeze();return b;
    });
    readonly DispatcherTimer timer=new(DispatcherPriority.Background);
    Appearance style=new();
    public Nightscape()
    {
        RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.HighQuality);
        timer.Tick+=(_,_)=>{
            if(style.Media is not {Animated:true} m){timer.Stop();return;}
            try{m.Next();timer.Interval=TimeSpan.FromMilliseconds(m.Delay);}
            catch{timer.Stop();}
        };
        IsVisibleChanged+=(_,_)=>Playback();
        Loaded+=(_,_)=>{if(Window.GetWindow(this) is Window window)window.StateChanged+=State;Playback();};
        Unloaded+=(_,_)=>{if(Window.GetWindow(this) is Window window)window.StateChanged-=State;Stop();};
    }
    void State(object? sender,EventArgs e)=>Playback();
    internal void Stop()=>timer.Stop();
    void Playback()
    {
        timer.Stop();
        if(style.Media is not {Animated:true} m)return;
        if(!style.Animate){m.Reset();return;}
        if(!IsVisible||Window.GetWindow(this)?.WindowState==WindowState.Minimized)return;
        timer.Interval=TimeSpan.FromMilliseconds(m.Delay);timer.Start();
    }
    internal void Configure(Appearance a){style=a;Playback();InvalidateVisual();}
    void DrawBanner(DrawingContext dc,Rect rect)
    {
        double w=rect.Width,h=rect.Height;
        bool forest=style.Scene==0;
        BitmapSource image=forest?Forest.Value:style.Media!.Image;
        dc.DrawRectangle(Ui.Color("#0D102B"),null,rect);
        // Keep the moon round and in frame even on ultrawide desktops.
        double area=forest?Math.Min(w,5.55*h):w;
        double scale=Math.Max(area/image.PixelWidth,h/image.PixelHeight)*style.Zoom/100;
        double width=scale*image.PixelWidth,height=scale*image.PixelHeight;
        double left=w-area+(area-width)*style.X/100,top=(h-height)*style.Y/100;
        dc.DrawImage(image,new Rect(left,top,width,height));
        var veil=new LinearGradientBrush(Ui.Color(forest?"#FA16152F":"#E70B0B1C").Color,
            Ui.Color("#00110F24").Color,0);
        veil.GradientStops[1].Offset=forest?.55:.82;
        dc.DrawRectangle(veil,null,rect);
        if(style.Shade>0)dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(style.Shade*2.55),0,0,0)),null,rect);
    }
}