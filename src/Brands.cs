using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ShapePath=System.Windows.Shapes.Path;

namespace Moonlithe;

// The tile of a service: its own mark, the icon of a running program, or the first letter.
internal static class Brands
{
    // Services without a glyph in Simple Icons get their colour and a letter.
    static readonly Dictionary<string,(string Colour,string Letter)> Letters=new(StringComparer.OrdinalIgnoreCase)
    {
        ["Госуслуги"]=("#0B5BD3","Г"),["Т-Банк"]=("#FFDD2D|#17171C","Т"),["Wildberries"]=("#CB11AB,#5B1E9E","WB"),
        ["Booking"]=("#003B95","B"),["HoYoverse"]=("#2D3F73,#5FA8E8","H"),["ANANTA"]=("#3FB7C9,#6A5AE0","A"),["Ями Аниме"]=("#FF8A5B,#E0457B","Я")
    };
    // More addresses than the catalog has, so a rule with any other name is recognised too.
    static readonly (string Name,string Targets)[] Extra=[
        ("YouTube","youtube.com,youtu.be,googlevideo.com,ytimg.com,youtube-nocookie.com"),
        ("ChatGPT","chatgpt.com,openai.com,oaistatic.com,ChatGPT.exe"),
        ("Discord","discord.gg,discord.media,discordapp.net,DiscordPTB.exe,DiscordCanary.exe"),
        ("Telegram","telegram.org,web.telegram.org,tdesktop.com,AyuGram.exe"),
        ("Claude","claude.com,claude.exe"),("GitHub","GitHubDesktop.exe,github.io"),
        ("TikTok","tiktokv.us,byteoversea.com"),("Twitch","Twitch.exe"),("Canva","Canva.exe")];
    static readonly Dictionary<string,string> Known=Build();
    static Dictionary<string,string> Build()
    {
        var map=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var (name,targets) in Extra.Concat(Catalog.Services.Select(s=>(s.Name,s.All))))
            foreach(string target in targets.Split(','))map.TryAdd(target,name);
        return map;
    }
    static bool Has(string name)=>BrandData.Glyphs.ContainsKey(name)||Letters.ContainsKey(name);

    internal static string? Find(string name,IEnumerable<string> targets)
    {
        if(Has(name))return name;
        foreach(string target in targets)
            for(string rest=target;;rest=rest[(rest.IndexOf('.')+1)..])
            {
                if(Known.TryGetValue(rest,out var brand) && Has(brand))return brand;
                // Parent domains, but never a bare ending like «com» or the «exe» of a program.
                if(rest.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || rest.Count(c=>c=='.')<2)break;
            }
        return null;
    }

    // «back|front»: the colour of the glyph is given only when white would not be seen.
    static Brush Ink(string colours)=>colours.Split('|') is [_,var ink]?Ui.Color(ink):Brushes.White;
    static Brush Fill(string colours)
    {
        var parts=colours.Split('|')[0].Split(',');
        if(parts.Length==1)return Ui.Color(parts[0]);
        var brush=new LinearGradientBrush{StartPoint=new Point(0,1),EndPoint=new Point(1,0)};
        for(int i=0;i<parts.Length;i++)brush.GradientStops.Add(new(Ui.Color(parts[i]).Color,(double)i/(parts.Length-1)));
        brush.Freeze();return brush;
    }

    internal static Border Tile(string name,IEnumerable<string> targets,double size=36)
    {
        var list=targets as string[]??targets.ToArray();
        string? brand=Find(name,list);
        var tile=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.28),BorderThickness=new Thickness(1),BorderBrush=Ui.Color("#24FFFFFF"),
            VerticalAlignment=VerticalAlignment.Center};
        if(brand!=null && BrandData.Glyphs.TryGetValue(brand,out var glyph))
        {
            tile.Background=Fill(glyph.Colour);
            var shape=Geometry.Parse("F1 "+glyph.Shape);shape.Freeze();
            // Words are wider than signs.
            double part=shape.Bounds.Width>shape.Bounds.Height*1.7?.74:.56;
            tile.Child=new ShapePath{Data=shape,Fill=Ink(glyph.Colour),Stretch=Stretch.Uniform,Width=size*part,Height=size*part,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            return tile;
        }
        var program=brand==null?list.Select(AppIcons.Get).FirstOrDefault(i=>i!=null):null;
        if(program!=null)
        {
            tile.Background=Ui.Color("#27262B");
            var image=new Image{Source=program,Width=size*.62,Height=size*.62,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            tile.Child=image;
            return tile;
        }
        var (colour,letter)=brand!=null && Letters.TryGetValue(brand,out var known)?known:
            ("#3B375B",name.Length==0?"?":System.Globalization.StringInfo.GetNextTextElement(name).ToUpperInvariant());
        tile.Background=Fill(colour);
        tile.Child=new TextBlock{Text=letter,FontSize=size*(letter.Length>1?.36:.45),FontWeight=FontWeights.Bold,Foreground=Ink(colour),
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        return tile;
    }
}

// Icons of programs that are running now, read from their own files.
internal static class AppIcons
{
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,ImageSource?> icons=new(StringComparer.OrdinalIgnoreCase);
    internal static ImageSource? Get(string app)=>icons.GetValueOrDefault(app);

    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder path,ref int length);
    static string? PathOf(int pid)
    {
        // PROCESS_QUERY_LIMITED_INFORMATION: enough for the path, also for programs of another level.
        IntPtr handle=OpenProcess(0x1000,false,pid);
        if(handle==IntPtr.Zero)return null;
        try
        {
            var path=new StringBuilder(1024);int length=path.Capacity;
            return QueryFullProcessImageNameW(handle,0,path,ref length)?path.ToString():null;
        }
        finally{CloseHandle(handle);}
    }

    // Returns true when there is something new to show.
    internal static bool Load(IEnumerable<string> apps)
    {
        var wanted=apps.Where(a=>a.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) && !icons.ContainsKey(a)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(wanted.Count==0)return false;
        bool found=false;
        foreach(var process in Process.GetProcesses())
            using(process)
            {
                try
                {
                    string name=process.ProcessName+".exe";
                    if(!wanted.Contains(name) || icons.ContainsKey(name) || PathOf(process.Id) is not string path)continue;
                    using var icon=System.Drawing.Icon.ExtractAssociatedIcon(path);
                    if(icon==null)continue;
                    var image=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                    icons[name]=image;found=true;
                }
                catch(Exception e) when(e is InvalidOperationException or ArgumentException or IOException or System.ComponentModel.Win32Exception or ExternalException or NotSupportedException){}
            }
        return found;
    }
}
