using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace Moonlithe;

// Names and the order of subscriptions, and QR codes from the screen.
public partial class SubscriptionWindow
{
    // The order while a tile is being dragged. Numbers are the places before the drag.
    int[]? moved;
    int held=-1;
    Point pressed;

    void NameClick(object sender,RoutedEventArgs e)
    {
        if(blocked||working||About is not {} about)return;
        NameBox.Text=about.Title;
        NameBox.Visibility=Visibility.Visible;TitleText.Visibility=NameButton.Visibility=Visibility.Collapsed;
        NameBox.Focus();NameBox.SelectAll();
    }
    void CloseName()
    {
        NameBox.Visibility=Visibility.Collapsed;TitleText.Visibility=Visibility.Visible;
        NameButton.Visibility=ShowIf(About!=null);
    }
    void NameKey(object sender,KeyEventArgs e)
    {
        if(e.Key is not (Key.Enter or Key.Escape))return;
        e.Handled=true;
        if(e.Key==Key.Enter)KeepName();else CloseName();
        NameButton.Focus();
    }
    void NameDone(object sender,KeyboardFocusChangedEventArgs e)=>KeepName();
    void KeepName()
    {
        if(NameBox.Visibility!=Visibility.Visible)return;
        string name=NameBox.Text;
        CloseName();
        // The list may be changing right now, and the change would be lost with it.
        if(working||current is not {} s||About==null)return;
        int part=Math.Max(0,tab);
        var next=s.Rename(part,name);
        if(ReferenceEquals(next,s)){if(name.Trim()!="" && name.Trim()!=s.Origins[part].Title)Message("Это похоже на ключ или ссылку. Придумай название попроще.",true);return;}
        Change(next,"Название сохранено: «"+next.Origins[part].Title+"». Обновление списка его не изменит.");
    }

    void TabDown(object sender,MouseButtonEventArgs e)
    {
        pressed=e.GetPosition(Tabs);
        int place=current?.Parts!=null && !working && Tabs.Keys.Count>0?Tabs.Near(pressed):0;
        held=place>0?int.Parse(Tabs.Keys[place]):-1;
    }
    void TabMove(object sender,MouseEventArgs e)
    {
        if(held<0 || working || e.LeftButton!=MouseButtonState.Pressed)return;
        var at=e.GetPosition(Tabs);
        if(moved==null)
        {
            if((at-pressed).Length<8)return;
            // The button under the mouse gives the mouse up, so there is no click at the end.
            if(!Tabs.CaptureMouse()){held=-1;return;}
            moved=Enumerable.Range(0,current!.Parts!.Count).ToArray();
            Tabs.Cursor=Cursors.SizeAll;tabTiles[held.ToString()].Opacity=.75;
        }
        Reorder(Tabs.Near(at)-1);
        e.Handled=true;
    }
    internal void Reorder(int place)
    {
        place=Math.Clamp(place,0,moved!.Length-1);
        if(moved[place]==held)return;
        var order=moved.Where(x=>x!=held).ToList();order.Insert(place,held);
        moved=order.ToArray();
        DrawTabs();
    }
    void TabUp(object sender,MouseButtonEventArgs e)
    {
        if(moved==null){held=-1;return;}
        e.Handled=true;Release(true);
    }
    void TabLost(object sender,MouseEventArgs e){if(moved!=null && !Tabs.IsMouseCaptured)Release(false);}
    void Release(bool keep)
    {
        int from=held,to=Array.IndexOf(moved!,held);
        moved=null;held=-1;
        tabTiles[from.ToString()].Opacity=1;Tabs.Cursor=null;
        if(Tabs.IsMouseCaptured)Tabs.ReleaseMouseCapture();
        if(keep && to!=from && !working)Arrange(from,to);else DrawTabs();
    }
    void TabKey(object sender,KeyEventArgs e)
    {
        var key=e.Key==Key.System?e.SystemKey:e.Key;
        if(Keyboard.Modifiers!=ModifierKeys.Alt || key is not (Key.Left or Key.Right or Key.Up or Key.Down) || current?.Parts is not {} parts || working || moved!=null)return;
        if(tabTiles.FirstOrDefault(x=>x.Value.IsKeyboardFocused).Key is not string at || int.Parse(at) is var from && from<0)return;
        e.Handled=true;
        int to=Math.Clamp(from+(key is Key.Left or Key.Up?-1:1),0,parts.Count-1);
        if(to==from)return;
        Arrange(from,to);
        tabTiles[to.ToString()].Focus();
    }
    internal void Arrange(int from,int to)
    {
        if(current is not {Parts:{} parts} s)return;
        var next=s.Move(from,to);
        if(!preview)
            try{store.Save(next);}
            catch{DrawTabs();Message("Порядок не сохранён. Проверь доступ к папке приложения.",true);return;}
        // Every tile keeps its subscription, only its number changes.
        var order=Enumerable.Range(0,parts.Count).ToList();order.RemoveAt(from);order.Insert(to,from);
        var tiles=tabTiles.ToDictionary();
        for(int i=0;i<order.Count;i++)if(tiles.TryGetValue(order[i].ToString(),out var tile))tabTiles[i.ToString()]=tile;
        if(tab>=0)tab=order.IndexOf(tab);
        serverTiles.Clear();
        current=next;
        Draw();
        Message("Порядок подписок сохранён.");
    }

    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    async void FromScreen(object sender,RoutedEventArgs e)
    {
        var before=current;
        await Work("Ищу QR-код на экране…",async ct=>{
            // The windows of Moonlithe stay where they are, but the picture shows what is behind them.
            var own=Application.Current.Windows.Cast<Window>().Select(w=>new WindowInteropHelper(w).Handle).Where(h=>h!=0).ToArray();
            string[] codes;
            try
            {
                foreach(var window in own)SetWindowDisplayAffinity(window,0x11);
                await Task.Delay(180,ct);
                codes=await Task.Run(QrCode.ReadScreens,ct);
            }
            finally{foreach(var window in own)SetWindowDisplayAffinity(window,0);}
            await AddCode(codes,"на экране",ct);
        });
        await MeasureNew(before);
    }
    async Task AddCode(string[] codes,string where,CancellationToken cancel)
    {
        var (text,about)=QrCode.Pick(codes,where);
        if(!Confirm("В QR-коде "+about+". Добавить?")){Message("Добавление отменено.");return;}
        await Add(text,cancel);
    }
}
