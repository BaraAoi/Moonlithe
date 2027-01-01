using System.Drawing.Imaging;
using ZXing;
using ZXing.Common;
using Forms=System.Windows.Forms;

namespace Moonlithe;

// Reads QR codes from the screen or a picture. Pixels stay in memory and are dropped right after.
internal static class QrCode
{
    const int MaxPixels=120_000_000;

    // Lines of 32-bit pixels: blue, green, red, unused.
    internal static string[] Read(byte[] pixels,int width,int height)
    {
        if(width<21 || height<21 || (long)width*height>MaxPixels || pixels.Length<(long)width*height*4)return [];
        var found=new List<string>();
        // A large code with soft edges is often easier to read at half the size, a tiny one at double.
        foreach(double scale in new[]{1,.5,2})
        {
            if(scale==2 && (long)width*height>4_000_000)continue;
            var (data,w,h)=scale==1?(pixels,width,height):Resize(pixels,width,height,scale);
            var reader=new BarcodeReaderGeneric{Options=new DecodingOptions{PossibleFormats=[BarcodeFormat.QR_CODE],TryHarder=true}};
            foreach(bool negative in new[]{false,true})
            {
                LuminanceSource source=new RGBLuminanceSource(data,w,h,RGBLuminanceSource.BitmapFormat.BGR32);
                // Light codes on a dark window are common in dark themes.
                if(negative)source=source.invert();
                foreach(var code in reader.DecodeMultiple(source)??[])
                    if(!string.IsNullOrWhiteSpace(code.Text) && !found.Contains(code.Text))found.Add(code.Text);
            }
            if(found.Count>0)break;
        }
        return found.ToArray();
    }

    static (byte[],int,int) Resize(byte[] pixels,int width,int height,double scale)
    {
        int w=(int)(width*scale),h=(int)(height*scale);
        var result=new byte[w*h*4];
        for(int y=0;y<h;y++)
            for(int x=0;x<w;x++)
                for(int c=0;c<3;c++)
                {
                    int to=(y*w+x)*4+c;
                    if(scale>1){result[to]=pixels[((int)(y/scale)*width+(int)(x/scale))*4+c];continue;}
                    int at=(y*2*width+x*2)*4+c;
                    result[to]=(byte)((pixels[at]+pixels[at+4]+pixels[at+width*4]+pixels[at+width*4+4])/4);
                }
        return (result,w,h);
    }

    internal static string[] ReadPicture(string file)
    {
        if(new FileInfo(file).Length>32*1024*1024)throw new InvalidDataException("Картинка больше 32 МБ.");
        try
        {
            using var picture=new System.Drawing.Bitmap(file);
            if((long)picture.Width*picture.Height>MaxPixels)throw new InvalidDataException("Картинка слишком большая.");
            // Transparent parts are white, as in most viewers.
            using var flat=new System.Drawing.Bitmap(picture.Width,picture.Height,PixelFormat.Format32bppRgb);
            using(var g=System.Drawing.Graphics.FromImage(flat)){g.Clear(System.Drawing.Color.White);g.DrawImage(picture,0,0,picture.Width,picture.Height);}
            return Read(Pixels(flat),flat.Width,flat.Height);
        }
        catch(Exception e) when(e is ArgumentException or OutOfMemoryException or System.Runtime.InteropServices.ExternalException){throw new InvalidDataException("Не удалось открыть картинку.");}
    }

    // Every monitor by itself.
    internal static string[] ReadScreens()
    {
        var found=new List<string>();
        foreach(var screen in Forms.Screen.AllScreens)
        {
            using var shot=new System.Drawing.Bitmap(screen.Bounds.Width,screen.Bounds.Height,PixelFormat.Format32bppRgb);
            try{using var g=System.Drawing.Graphics.FromImage(shot);g.CopyFromScreen(screen.Bounds.Location,default,shot.Size);}
            catch(System.ComponentModel.Win32Exception){throw new InvalidDataException("Windows не дала прочитать экран. Сохрани картинку с QR-кодом и открой её кнопкой «Из файла».");}
            found.AddRange(Read(Pixels(shot),shot.Width,shot.Height));
        }
        return found.Distinct().ToArray();
    }

    static byte[] Pixels(System.Drawing.Bitmap picture)
    {
        var data=picture.LockBits(new(0,0,picture.Width,picture.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try
        {
            // The stride of 32-bit pixels is exactly their width.
            var result=new byte[picture.Width*picture.Height*4];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0,result,0,result.Length);
            return result;
        }
        finally{picture.UnlockBits(data);}
    }

    // The one that can be a subscription or a server, and what to ask about it.
    internal static (string Text,string About) Pick(string[] codes,string where)
    {
        if(codes.Length==0)throw new InvalidDataException($"QR-код {where} не найден. Открой его целиком и покрупнее.");
        var fit=new List<(string,string)>();
        foreach(var code in codes)
            try
            {
                string text=SubscriptionParser.Clean(code);
                if(SubscriptionParser.IsLink(text)){fit.Add((text,"ссылка на подписку с сайта "+SubscriptionParser.Link(text).IdnHost));continue;}
                var nodes=SubscriptionParser.Parse(text).Nodes;
                fit.Add((text,nodes.Count==1?$"сервер «{nodes[0].Caption}», {nodes[0].Host}":Ui.Count(nodes.Count,"сервер","сервера","серверов")));
            }
            catch(InvalidDataException){}
        return fit.Count switch
        {
            0=>throw new InvalidDataException("В QR-коде нет ссылки на подписку или ключа сервера."),
            1=>fit[0],
            _=>throw new InvalidDataException("Найдено несколько QR-кодов с серверами. Оставь один и повтори.")
        };
    }
}
