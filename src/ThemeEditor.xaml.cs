using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Moonlithe;

public partial class ThemeEditor : UserControl
{
    readonly MainWindow host;
    readonly Appearance initial;
    Appearance draft;
    bool sync;
    readonly Slider zoom,x,y,shade,height,row,radius;
    internal ThemeEditor(MainWindow window,Appearance current)
    {
        host=window;initial=draft=current;
        InitializeComponent();
        Sample.Fill=new VisualBrush(window.ShellContent){Stretch=Stretch.Uniform,AutoLayoutContent=false};
        Slider Add(StackPanel group,string title,int min,int max,string suffix)
        {
            var label=new DockPanel{Margin=new Thickness(0,10,0,2)};
            var amount=new TextBlock{Foreground=Ui.Color("#BBB5D4"),FontSize=12};
            DockPanel.SetDock(amount,Dock.Right);label.Children.Add(amount);
            label.Children.Add(new TextBlock{Text=title,FontSize=13});
            var input=new Slider{Minimum=min,Maximum=max,TickFrequency=1,IsSnapToTickEnabled=true,
                IsMoveToPointEnabled=true,Height=20,ToolTip=title};
            System.Windows.Automation.AutomationProperties.SetName(input,title);
            input.ValueChanged+=(_,_)=>{amount.Text=input.Value+suffix;if(!sync)Edit(this,new RoutedEventArgs());};
            amount.Text=min+suffix;
            group.Children.Add(label);group.Children.Add(input);return input;
        }
        zoom=Add(Crop,"Масштаб",100,250,"%");x=Add(Crop,"По горизонтали",0,100,"%");
        y=Add(Crop,"По вертикали",0,100,"%");shade=Add(Crop,"Затемнение",0,85,"%");
        height=Add(Sizes,"Высота заставки",130,220," px");row=Add(Sizes,"Высота строк",48,76," px");
        radius=Add(Sizes,"Скругление заставки",0,32," px");
        void Preset(string title,Appearance a)
        {
            var swatch=new Border{Height=21,CornerRadius=new CornerRadius(5),Margin=new Thickness(0,0,0,7),
                Background=new LinearGradientBrush(Ui.Color(a.Base).Color,Ui.Color(title=="Лес"?"#5588BB":a.Accent).Color,15)};
            var stack=new StackPanel{Width=78};stack.Children.Add(swatch);
            stack.Children.Add(new TextBlock{Text=title,FontSize=12,HorizontalAlignment=HorizontalAlignment.Center});
            var b=new Button{Content=stack,Padding=new Thickness(3),Margin=new Thickness(3,0,3,0),Height=68};
            b.Click+=(_,_)=>LoadLook(a);Presets.Children.Add(b);
        }
        Preset("Лес",new());
        Preset("Ice",new(){Scene=1});
        Preset("Север",new(){Base="#0E1120",Accent="#5367AC",Row=50,Height=144,Radius=10});
        Preset("Слива",new(){Base="#1A101E",Accent="#905581",Height=186,Radius=26});
        foreach(string hex in new[]{"#596699","#4D739B","#277674","#357358","#95622F","#A45062","#905581","#7560E2"}){
            var chip=new Button{Background=Ui.Color(hex),ToolTip="Акцент "+hex,Height=24,MinHeight=0,Padding=new Thickness(0),Margin=new Thickness(3,0,3,0)};
            chip.Click+=(_,_)=>LoadLook(draft with {Accent=hex});
            ColorsBar.Children.Add(chip);
        }
        LoadLook(current);
    }
    void LoadLook(Appearance a)
    {
        sync=true;
        var old=draft;draft=a;
        zoom.Value=a.Zoom;x.Value=a.X;y.Value=a.Y;shade.Value=a.Shade;
        height.Value=a.Height;row.Value=a.Row;radius.Value=a.Radius;
        Side.IsChecked=a.Right;Details.IsChecked=a.Details;Play.IsChecked=a.Animate;
        Play.Visibility=a.Media?.Animated==true?Visibility.Visible:Visibility.Collapsed;
        Crop.Visibility=a.Scene==1?Visibility.Collapsed:Visibility.Visible;
        Hint.Text=a.Media!=null?$"Своя заставка  ·  {a.Media.Image.PixelWidth} × {a.Media.Image.PixelHeight}":"PNG, JPEG, BMP или GIF до 24 МБ";
        Problem.Text="";
        int i=0;
        foreach(var b in new[]{Pines,Classic,FileButton})
            b.SetResourceReference(BackgroundProperty,i++==a.Scene?"Tint":"Raised");
        BaseColor.Content="Фон";BaseColor.Background=Ui.Color(a.Base);
        AccentColor.Content="Акцент";AccentColor.Background=Ui.Color(a.Accent);
        sync=false;
        host.ApplyLook(a);
        if(old.Media!=initial.Media&&old.Media!=a.Media)old.Media?.Dispose();
    }
    void Edit(object sender,RoutedEventArgs e)
    {
        if(sync)return;
        draft=draft with {Zoom=(int)zoom.Value,X=(int)x.Value,Y=(int)y.Value,Shade=(int)shade.Value,
            Height=(int)height.Value,Row=(int)row.Value,Radius=(int)radius.Value,Right=Side.IsChecked==true,
            Details=Details.IsChecked==true,Animate=Play.IsChecked==true};
        host.ApplyLook(draft);
    }
    void BackgroundChoice(int scene,byte[]? file=null)=>LoadLook(draft with {Scene=scene,Picture=file,
        Media=file==null?null:new BannerMedia(file),X=50,Y=50,Zoom=100,Shade=0,Animate=true});
    void ForestClick(object sender,RoutedEventArgs e)=>BackgroundChoice(0);
    void ClassicClick(object sender,RoutedEventArgs e)=>BackgroundChoice(1);
    void Reset(object sender,RoutedEventArgs e)=>LoadLook(new());
    void Choose(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Title="Заставка Moonlithe",Filter="Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif"};
        if(dialog.ShowDialog(host)!=true)return;
        try{
            using var f=File.OpenRead(dialog.FileName);
            if(f.Length>BannerMedia.Limit)throw new InvalidDataException("Выбери файл до 24 МБ.");
            var bytes=new byte[f.Length];f.ReadExactly(bytes);BackgroundChoice(2,bytes);
        }catch(InvalidDataException ex){Problem.Text=ex.Message;}
        catch(Exception){Problem.Text="Не удалось прочитать изображение. Выбери другой файл.";}
    }
    void PickBase(object sender,RoutedEventArgs e)=>Pick(false);
    void PickAccent(object sender,RoutedEventArgs e)=>Pick(true);
    void Pick(bool accent)
    {
        var c=Ui.Color(accent?draft.Accent:draft.Base).Color;
        using var dlg=new System.Windows.Forms.ColorDialog{FullOpen=true,Color=System.Drawing.Color.FromArgb(c.R,c.G,c.B)};
        if(dlg.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;
        var rgb=dlg.Color;
        // Limit luminance so white labels stay readable on any hue.
        double factor=Math.Min(1,(accent?112:49)/Math.Max(1,rgb.R*.24+rgb.G*.66+rgb.B*.10));
        string hex=$"#{(int)(rgb.R*factor):X2}{(int)(rgb.G*factor):X2}{(int)(rgb.B*factor):X2}";
        LoadLook(accent?draft with {Accent=hex}:draft with {Base=hex});
        if(factor<1)Problem.Text="Оттенок затемнён для читаемости текста.";
    }
    void Save(object sender,RoutedEventArgs e)
    {
        try{host.FinishAppearance(draft);}
        catch(Exception){Problem.Text="Не удалось сохранить оформление. Проверь доступ к папке профиля.";}
    }
    void Back(object sender,RoutedEventArgs e)=>Cancel();
    internal void Cancel()
    {
        host.FinishAppearance(null);
        if(draft.Media!=initial.Media)draft.Media?.Dispose();
    }
}