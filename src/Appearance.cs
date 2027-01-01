using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moonlithe;

internal sealed record Appearance
{
    internal static readonly string FileName=Path.Combine(Path.GetDirectoryName(Vault.DefaultPath)!,"appearance-ice.json");
    public string Base {get;init;}="#0C0B11";
    public string Accent {get;init;}="#7560E2";
    public int Height {get;init;}=164;
    public int Row {get;init;}=58;
    public int Radius {get;init;}=18;
    public bool Right {get;init;}
    public bool Details {get;init;}=true;
    public int Scene {get;init;}
    public int Shade {get;init;}
    public int Zoom {get;init;}=100;
    public int X {get;init;}=50;
    public int Y {get;init;}=50;
    public bool Animate {get;init;}=true;
    [JsonIgnore] public BannerMedia? Media {get;init;}
    // Embed a private copy, so moving the source can't break a saved theme.
    public byte[]? Picture {get;init;}
    public static Appearance Read(string path)
    {
        if(!File.Exists(path))return new();
        if(new FileInfo(path).Length>34*1024*1024)throw new InvalidDataException();
        using var file=File.OpenRead(path);
        var a=JsonSerializer.Deserialize<Appearance>(file)??throw new InvalidDataException();
        static bool Valid(string? s)=>s is {Length:7} && s[0]=='#' && s.Skip(1).All(Uri.IsHexDigit);
        if(!Valid(a.Base)||!Valid(a.Accent)||a.Height is <130 or >220||a.Row is <48 or >76||
           a.Radius is <0 or >32||a.Scene is <0 or >2||a.Shade is <0 or >85||
           a.Zoom is <100 or >250||a.X is <0 or >100||a.Y is <0 or >100)throw new InvalidDataException();
        return a.Scene==2?a with {Media=new BannerMedia(a.Picture??throw new InvalidDataException())}:a;
    }
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var f=File.Create(temp))JsonSerializer.Serialize(f,this);
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

public partial class MainWindow
{
    Appearance look=new();
    internal ThemeEditor? editor;
    internal void ApplyLook(Appearance a)
    {
        Color Mix(Color x,Color y,double t)=>Color.FromRgb(
            (byte)Math.Round(x.R+(y.R-x.R)*t),(byte)Math.Round(x.G+(y.G-x.G)*t),(byte)Math.Round(x.B+(y.B-x.B)*t));
        var bg=Ui.Color(a.Base).Color;
        var accent=Ui.Color(a.Accent).Color;
        void Set(string key,Color value)=>Resources[key]=new SolidColorBrush(value);
        void Surface(string key,double light)=>Set(key,Mix(bg,Colors.White,light));
        if(a.Base=="#0C0B11"){
            foreach(var k in new[]{"Ground","Side","Panel","Raised","Well","Pop"})Resources.Remove(k);
        }else{
            Surface("Ground",0);Surface("Side",.032);Surface("Panel",.067);
            Surface("Raised",.13);Surface("Well",.012);Surface("Pop",.105);
        }
        if(a.Accent=="#7560E2"&&a.Base=="#0C0B11"){
            foreach(var k in new[]{"Solid","Tint","Mark","Lilac"})Resources.Remove(k);
        }else{
            Set("Tint",Mix(bg,accent,.39));Set("Mark",accent);Set("Lilac",Mix(accent,Colors.White,.44));
            Set("Solid",accent);
        }
        Grid.SetColumn(Sidebar,a.Right?1:0);Grid.SetColumn(Pages,a.Right?0:1);
        ShellContent.ColumnDefinitions[0].Width=a.Right?new GridLength(1,GridUnitType.Star):new GridLength(200);
        ShellContent.ColumnDefinitions[1].Width=a.Right?new GridLength(200):new GridLength(1,GridUnitType.Star);
        Sidebar.BorderThickness=a.Right?new Thickness(1,0,0,0):new Thickness(0,0,1,0);
        Hero.Height=a.Height;HeroFrame.CornerRadius=new CornerRadius(a.Radius);
        Landscape.Configure(a);
        if(!Landscape.Active)Connect.SetResourceReference(BackgroundProperty,"Solid");
        foreach(var row in rows)row.Note.Visibility=ShowIf(a.Details);
        foreach(var line in Rows.Children.OfType<RuleRow>().Concat(Links.Children.OfType<RuleRow>()))line.Height=a.Row;
        layout=a;
    }
    Appearance layout=new();
    internal void OpenAppearance(object sender,RoutedEventArgs e)
    {
        if(busy||editor!=null||Overlay.IsVisible||StrategyOverlay.IsVisible)return;
        e.Handled=true;
        ShowPage(0);
        editor=new ThemeEditor(this,look);
        ShellContent.IsHitTestVisible=false;
        EditorSlot.Child=editor;EditorSlot.Visibility=Visibility.Visible;
        editor.Focus();
    }
    internal void FinishAppearance(Appearance? next)
    {
        var old=look;
        if(next!=null){
            if(!preview)next.Save(Appearance.FileName);
            look=next;
        }
        ApplyLook(look);
        if(old.Media!=look.Media)old.Media?.Dispose();
        EditorSlot.Visibility=Visibility.Collapsed;EditorSlot.Child=null;
        editor=null;ShellContent.IsHitTestVisible=true;NavRules.Focus();
    }
}