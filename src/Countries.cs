using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace Moonlithe;

internal sealed record Country(string Code,string Name,double Latitude,double Longitude,int Cell);

// Finds the country of a server by its name. The answer never affects routing, only grouping and pictures.
internal static partial class Countries
{
    internal static readonly Country Unknown=new("?","Другие серверы",0,0,0);
    static readonly (Country Country,string[] Words)[] All=Table.Split('\n',StringSplitOptions.TrimEntries).Select((line,i)=>{
        var p=line.Split('|');
        double Number(string text)=>double.Parse(text,CultureInfo.InvariantCulture);
        string[] words=[p[1],p[2],..p[5].Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)];
        return (new Country(p[0],p[1],Number(p[3]),Number(p[4]),i+1),words);
    }).ToArray();
    static readonly Dictionary<string,Country> ByCode=All.ToDictionary(x=>x.Country.Code,x=>x.Country);
    // Longer names first: «Северная Македония» before «Македония».
    static readonly (Regex Word,Country Country)[] Words=All.SelectMany(x=>x.Words.Select(w=>(Word:w,x.Country)))
        .OrderByDescending(x=>x.Word.Length).Select(x=>(new Regex(@"(?<!\p{L})"+Regex.Escape(x.Word)+@"(?!\p{L})",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),x.Country)).ToArray();
    static readonly Dictionary<string,Country> Cache=[];
    // LA-1 is Los Angeles more often than Laos. For these only the flag and the name count.
    static readonly HashSet<string> Doubtful=["LA","PS","IM","SO","KY","BS","GL"];

    internal static Country Get(string code)=>ByCode.GetValueOrDefault(code)??Unknown;
    internal static Country Of(VpnNode node)=>Of(node.Name);
    internal static Country Of(string name)
    {
        lock(Cache)
        {
            if(Cache.TryGetValue(name,out var known))return known;
            if(Cache.Count>2000)Cache.Clear();
            return Cache[name]=Find(name);
        }
    }
    static Country Find(string name)
    {
        // Two regional indicators are a flag: 🇩🇪 is D and E.
        foreach(Match flag in Regex.Matches(name,@"(?:\ud83c[\udde6-\uddff]){2}"))
            if(Get(new string([(char)('A'+flag.Value[1]-0xdde6),(char)('A'+flag.Value[3]-0xdde6)])) is var country && country!=Unknown)return country;
        foreach(var (word,country) in Words)if(word.IsMatch(name))return country;
        // DE-1, [NL], us02. Lower case only with a number: «in», «it» and «no» are words too.
        foreach(Match code in Regex.Matches(name,@"(?<![\p{L}\p{N}])(?:([A-Z]{2})(?![\p{L}])|([a-z]{2})(?=[-_]?\d))"))
            if(code.Value.ToUpperInvariant() is var two && !Doubtful.Contains(two) && Get(two is "UK"?"GB":two) is var country && country!=Unknown)return country;
        return Unknown;
    }

    static Stream Resource(string name)=>typeof(Countries).Assembly.GetManifestResourceStream(name)??throw new InvalidOperationException("Нет ресурса "+name);

    // circle-flags: every line is a code and its shapes, «colour path», on a 512×512 canvas.
    static readonly Lazy<Dictionary<string,string>> FlagLines=new(()=>{
        using var reader=new StreamReader(Resource("Flags.txt"));
        return reader.ReadToEnd().Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries).ToDictionary(l=>l[..2],l=>l[3..]);
    });
    static readonly Dictionary<string,Drawing?> Flags=[];
    internal static Drawing? Flag(string code)
    {
        if(Flags.TryGetValue(code,out var ready))return ready;
        DrawingGroup? group=null;
        if(FlagLines.Value.TryGetValue(code,out var line))
        {
            group=new DrawingGroup{ClipGeometry=new EllipseGeometry(new Point(256,256),256,256)};
            foreach(var shape in line.Split('|'))
                group.Children.Add(new GeometryDrawing(Ui.Color("#"+shape[..6]),null,Geometry.Parse(shape[7..])));
            group.Freeze();
        }
        return Flags[code]=group;
    }
    // Natural Earth, one byte per quarter of a degree from 84° N to 56° S: 0 is the sea, otherwise a line of the table.
    internal const int PerDegree=4,Columns=360*PerDegree,Rows=140*PerDegree;
    internal const double North=84;
    static readonly Lazy<byte[]> Cells=new(()=>{
        using var unpacked=new DeflateStream(Resource("World.bin"),CompressionMode.Decompress);
        var cells=new byte[Columns*Rows];
        unpacked.ReadExactly(cells);
        return cells;
    });
    internal static byte[] World=>Cells.Value;
}

// A round flag. A country without one, and an unknown country, gets its code or a globe.
public sealed class Flag : FrameworkElement
{
    public static readonly DependencyProperty CodeProperty=DependencyProperty.Register(nameof(Code),typeof(string),typeof(Flag),
        new FrameworkPropertyMetadata("",FrameworkPropertyMetadataOptions.AffectsRender));
    public string Code {get=>(string)GetValue(CodeProperty);set=>SetValue(CodeProperty,value);}
    static readonly Pen Edge=Line("#38FFFFFF",1);
    static readonly Brush Shade=Soft();
    static Pen Line(string color,double width){var pen=new Pen(Ui.Color(color),width);pen.Freeze();return pen;}
    static Brush Soft()
    {
        var brush=new LinearGradientBrush(Color.FromArgb(54,255,255,255),Color.FromArgb(64,0,0,0),90);
        brush.GradientStops.Insert(1,new(Color.FromArgb(0,255,255,255),.42));brush.GradientStops.Insert(2,new(Color.FromArgb(0,0,0,0),.6));
        brush.Freeze();return brush;
    }
    protected override void OnRender(DrawingContext dc)
    {
        double size=Math.Min(ActualWidth,ActualHeight),half=size/2;
        if(size<2)return;
        var middle=new Point(ActualWidth/2,ActualHeight/2);
        if(Countries.Flag(Code) is {} flag)
        {
            dc.PushTransform(new MatrixTransform(size/512,0,0,size/512,middle.X-half,middle.Y-half));
            dc.DrawDrawing(flag);
            dc.Pop();
            dc.DrawEllipse(Shade,null,middle,half,half);
        }
        else
        {
            dc.DrawEllipse(Ui.Color("#3B375B"),null,middle,half,half);
            double glyph=size*.56;
            dc.PushTransform(new MatrixTransform(glyph/24,0,0,glyph/24,middle.X-glyph/2,middle.Y-glyph/2));
            var pen=Line("#CFC8FF",1.7);
            dc.DrawEllipse(null,pen,new Point(12,12),10,10);dc.DrawEllipse(null,pen,new Point(12,12),4.2,10);dc.DrawLine(pen,new Point(2,12),new Point(22,12));
            dc.Pop();
        }
        dc.DrawEllipse(null,Edge,middle,half-.5,half-.5);
    }
}
