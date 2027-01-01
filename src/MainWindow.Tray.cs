using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;

namespace Moonlithe;

public partial class MainWindow
{
    Forms.NotifyIcon? tray;
    Forms.ToolStripMenuItem? trayToggle;

    void InitTray()
    {
        trayToggle=new("Включить правила",null,(_,_)=>Dispatcher.InvokeAsync(async ()=>{
            if(busy||editor!=null||editingSubscription||Overlay.IsVisible||StrategyOverlay.IsVisible)return;
            Reveal();await Toggle();
        }));
        var place=new Forms.ToolStripMenuItem("Страна VPN");
        var menu=NightMenu.Create();
        menu.Items.Add("Открыть Moonlithe",null,(_,_)=>Dispatcher.InvokeAsync(Reveal));
        menu.Items.Add(trayToggle);menu.Items.Add(place);menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выйти",null,(_,_)=>Dispatcher.InvokeAsync(ExitApp));
        place.DropDown.Renderer=menu.Renderer;place.DropDown.Font=menu.Font;place.DropDown.ImageScalingSize=menu.ImageScalingSize;
        // The list is made when it is opened: by then the ping or the subscription may be another.
        menu.Opening+=(_,_)=>FillCountries(place);
        FillCountries(place);
        using var stream=Application.GetResourceStream(new Uri("/Moonlithe;component/Moonlithe.ico",UriKind.Relative)).Stream;
        tray=new Forms.NotifyIcon{Text=Edition.Title,Icon=new Icon(stream),ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=(_,_)=>Dispatcher.InvokeAsync(Reveal);
    }

    internal void FillCountries(Forms.ToolStripMenuItem place)
    {
        foreach(Forms.ToolStripItem old in place.DropDownItems.Cast<Forms.ToolStripItem>().ToArray()){old.Image?.Dispose();old.Dispose();}
        place.DropDownItems.Clear();
        var s=subscription;
        place.Enabled=s is {Active:true} && !busy && !editingSubscription;
        if(s is not {Active:true})return;
        void Add(string code,string name,int? ms)
        {
            var item=new Forms.ToolStripMenuItem(name,code==""?null:FlagImage(code),(_,_)=>Dispatcher.InvokeAsync(()=>PickCountry(code)))
                {Checked=s.Automatic && s.Area==code,ShortcutKeyDisplayString=ms!=null?ms+" мс":""};
            place.DropDownItems.Add(item);
        }
        int? Best(IEnumerable<int> nodes)=>nodes.Select(i=>s.Ping?.Ms[i]).Where(x=>x>0).Min();
        var nodes=Enumerable.Range(0,s.Nodes.Count).Where(i=>s.Usable(i) && (s.Only is not int only || s.PartOf(i)==only)).ToArray();
        Add("","Самый быстрый",Best(nodes));
        place.DropDownItems.Add(new Forms.ToolStripSeparator());
        foreach(var group in nodes.GroupBy(i=>Countries.Of(s.Nodes[i])).Where(g=>g.Key!=Countries.Unknown)
            .Select(g=>(Country:g.Key,Ms:Best(g))).OrderBy(g=>g.Ms??int.MaxValue).ThenBy(g=>g.Country.Name))
            Add(group.Country.Code,group.Country.Name,group.Ms);
    }

    // The flag of the window, drawn for a menu that is not WPF.
    static Bitmap FlagImage(string code)
    {
        const int size=40;
        var flag=new Flag{Code=code,Width=size,Height=size};
        flag.Measure(new System.Windows.Size(size,size));flag.Arrange(new Rect(0,0,size,size));
        var target=new RenderTargetBitmap(size,size,96,96,System.Windows.Media.PixelFormats.Pbgra32);target.Render(flag);
        var file=new PngBitmapEncoder();file.Frames.Add(BitmapFrame.Create(target));
        using var data=new MemoryStream();file.Save(data);data.Position=0;
        using var read=new Bitmap(data);
        return new Bitmap(read);
    }
}

// The menu of the tray in the colours of the window.
internal sealed class NightMenu() : Forms.ToolStripProfessionalRenderer(new Colours())
{
    static readonly Color Back=Color.FromArgb(0x1C,0x1B,0x22),Hot=Color.FromArgb(0x33,0x31,0x40),Edge=Color.FromArgb(0x38,0x37,0x3C),
        Ink=Color.FromArgb(0xF5,0xF5,0xF7),Muted=Color.FromArgb(0xA3,0xA2,0xA5),Mark=Color.FromArgb(0xA9,0x9D,0xFF);
    sealed class Colours : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground=>Back;
        public override Color MenuBorder=>Edge;
        public override Color ImageMarginGradientBegin=>Back;
        public override Color ImageMarginGradientMiddle=>Back;
        public override Color ImageMarginGradientEnd=>Back;
        public override Color CheckBackground=>Color.Transparent;
        public override Color CheckSelectedBackground=>Color.Transparent;
        public override Color CheckPressedBackground=>Color.Transparent;
        public override Color ButtonSelectedBorder=>Color.Transparent;
    }
    internal static Forms.ContextMenuStrip Create()=>new(){Renderer=new NightMenu(),Font=new Font("Segoe UI",9.5f),ShowImageMargin=true,ImageScalingSize=new System.Drawing.Size(18,18)};
    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if(!e.Item.Selected||!e.Item.Enabled)return;
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        using var path=Round(new RectangleF(4,1,e.Item.Width-8,e.Item.Height-2),6);using var brush=new SolidBrush(Hot);
        g.FillPath(brush,path);
    }
    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        // The second text of an item is the ping.
        bool ping=e.Item is Forms.ToolStripMenuItem {ShortcutKeyDisplayString:{Length:>0} time} && e.Text==time;
        e.TextColor=!e.Item.Enabled||ping?Muted:Ink;
        base.OnRenderItemText(e);
    }
    protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e){e.ArrowColor=e.Item?.Enabled==true?Ink:Muted;base.OnRenderArrow(e);}
    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen=new Pen(Edge);
        e.Graphics.DrawLine(pen,10,e.Item.Height/2,e.Item.Width-10,e.Item.Height/2);
    }
    // The chosen country: a ring around its flag, or a dot where there is no flag.
    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        var place=e.ImageRectangle;
        if(e.Item.Image==null){using var dot=new SolidBrush(Mark);g.FillEllipse(dot,place.X+place.Width/2f-4,place.Y+place.Height/2f-4,8,8);}
    }
    protected override void OnRenderItemImage(Forms.ToolStripItemImageRenderEventArgs e)
    {
        var g=e.Graphics;g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.SmoothingMode=SmoothingMode.AntiAlias;
        var place=e.ImageRectangle;
        if(e.Image!=null)g.DrawImage(e.Image,place);
        if(e.Item is not Forms.ToolStripMenuItem {Checked:true})return;
        using var pen=new Pen(Mark,2);g.DrawEllipse(pen,RectangleF.Inflate(place,1.5f,1.5f));
    }
    static GraphicsPath Round(RectangleF r,float radius)
    {
        var path=new GraphicsPath();float d=radius*2;
        path.AddArc(r.X,r.Y,d,d,180,90);path.AddArc(r.Right-d,r.Y,d,d,270,90);path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);path.AddArc(r.X,r.Bottom-d,d,d,90,90);
        path.CloseFigure();return path;
    }
}
