using System.Windows;
using System.Windows.Controls;

namespace Moonlithe;

// The page with live connections.
public partial class MainWindow
{
    const int LinksIndex=5,MostLinks=80;
    sealed class Shown(RuleRow card){internal readonly RuleRow Card=card;internal Talk Talk=null!;internal DateTimeOffset Seen;}
    readonly Dictionary<string,Shown> links=[];
    readonly SystemConnections windows=new();
    Talk[] talks=[];
    bool reading,throughCore;

    async Task ReadLinks()
    {
        if(reading)return;
        reading=true;
        try
        {
            bool core=session.Active && session.Tunnel && session.Connected;
            var list=core?await session.Connections():await Task.Run(windows.Read);
            if(page==LinksIndex && !busy)ShowLinks(list,core);
        }
        catch(Exception e) when(e is InvalidOperationException or IOException or TimeoutException or JsonException){}
        finally{reading=false;}
    }

    internal void ShowLinks(Connection[] list,bool core)
    {
        throughCore=core;
        talks=Talk.Group(list.Where(c=>!System.Net.IPAddress.TryParse(c.Address,out var ip)||!Profile.IsLocal(ip)));
        LoadIcons(talks.Select(t=>t.App).Where(a=>a!="").Distinct(StringComparer.OrdinalIgnoreCase));
        DrawLinks();
    }

    void DrawLinks()
    {
        if(page!=LinksIndex)return;
        string wanted=LinkFind.Text.Trim();
        LinkHint.Visibility=ShowIf(LinkFind.Text=="");
        LinksNote.Text=session.Active||throughCore?throughCore?"Нажми режим, и для сайта или программы появится правило.":"Без VPN видны только программы и адреса Windows. Режим можно задать и здесь."
            :"Правила выключены, всё идёт напрямую. Режим можно задать заранее.";
        var now=DateTimeOffset.UtcNow;
        var plan=settings.Profile(false);
        var active=session.Current;
        foreach(var talk in talks.OrderByDescending(t=>t.Bytes).ThenByDescending(t=>t.Items.Length))
        {
            if(!links.TryGetValue(talk.Key,out var row))
            {
                if(links.Count>=MostLinks)continue;
                var card=new RuleRow(talk.Title,[talk.Named?talk.Items[0].Host:talk.App!=""?talk.App:talk.Site,talk.App]){Height=layout.Row};
                links[talk.Key]=row=new(card);
                var own=row;
                card.Picker.Chosen+=mode=>Assign(own.Talk,mode);
                card.Open+=()=>OpenLink(own.Talk);
                Links.Children.Add(card);
                if(links.Count<14 && Links.IsVisible)Motion.Arrive(card,0);
            }
            row.Talk=talk;row.Seen=now;
        }
        // Nothing moves or disappears under the pointer.
        bool still=LinkScroll.IsMouseOver;
        foreach(var (key,row) in links.ToArray())
        {
            bool gone=row.Seen!=now;
            if(gone && !still && now-row.Seen>TimeSpan.FromSeconds(8)){Links.Children.Remove(row.Card);links.Remove(key);continue;}
            var talk=row.Talk;
            var match=talk.Items[0].Match(plan);
            row.Card.Picker.Set(match.Mode);
            row.Card.Opacity=gone?.45:1;
            row.Card.Edit.ToolTip=match.Rule==null?"Создать правило и настроить его":"Изменить правило «"+match.Rule.Name+"»";
            row.Card.Face.ToolTip=string.Join("\n",talk.Items.Select(c=>(c.Host!=""?c.Host:c.Address)+":"+c.Port).Distinct().Take(8));
            var way=active!=null||throughCore?talk.Items[0].Mode(active??plan):Route.Direct;
            row.Card.Note.Text=string.Join(", ",new[]{talk.Site!="" && talk.App!=""?talk.App:"",
                gone?"закрыто":Ui.Count(talk.Items.Length,"соединение","соединения","соединений"),Talk.Size(talk.Bytes),
                way==Route.Vpn?Through(talk.Items[0].Way):"",way!=match.Mode && !gone?"сейчас "+(way==Route.Direct?"напрямую":Ui.Label(way)):""}.Where(x=>x!=""));
            row.Card.Visibility=ShowIf(wanted=="" || (talk.Title+" "+talk.App+" "+string.Join(' ',talk.Items.Select(c=>c.Host))).Contains(wanted,StringComparison.OrdinalIgnoreCase));
        }
        var shown=Links.Children.OfType<RuleRow>().Where(r=>r.Visibility==Visibility.Visible).ToArray();
        for(int i=0;i<shown.Length;i++)shown[i].First=i==0;
        bool any=shown.Length>0;
        NoLinks.Visibility=ShowIf(!any);
        NoLinks.Text=wanted!=""?"Совпадений нет.":"Соединений сейчас нет. Открой сайт или программу, и они появятся здесь.";
    }
    // The server behind «vpn» or behind the key of a server.
    string Through(string way)=>way=="vpn" || way.Length<2?"":subscription?.Nodes.FirstOrDefault(n=>Profile.NodeKey(n)==way[1..])?.Caption??"";
    void FindLink(object sender,TextChangedEventArgs e){if(NoLinks!=null)DrawLinks();}

    Rule? RuleOf(Talk talk)=>talk.Items[0].Match(settings.Profile(false)).Rule is {} copy?settings.Rules.FirstOrDefault(r=>r.Name==copy.Name):null;
    void Assign(Talk talk,Route mode)
    {
        if(RuleOf(talk) is {} rule){rule.Mode=mode;Changed();return;}
        try
        {
            var made=talk.Suggest(settings.Rules,mode);
            var plan=settings.Profile(false);plan.Rules.Insert(0,made);
            settings.Rules=plan.Validated().Rules;
            Changed();
            if(!session.Active)SetNotice("Правило «"+made.Name+"» добавлено. Оно заработает, когда включишь правила.");
        }
        catch(InvalidDataException e){SetNotice(e.Message);DrawLinks();}
    }
    void OpenLink(Talk talk)
    {
        if(RuleOf(talk) is {} rule){OpenEdit(rule);return;}
        try
        {
            var made=talk.Suggest(settings.Rules,talk.Items[0].Match(settings.Profile(false)).Mode);
            OpenEdit(null);
            EditName.Text=made.Name;EditTargets.Text=string.Join(Environment.NewLine,made.Targets());EditMode.Set(made.Mode);
            EditRouteOptions(made.Mode);ShowForm(true,false);
        }
        catch(InvalidDataException e){SetNotice(e.Message);}
    }
}
