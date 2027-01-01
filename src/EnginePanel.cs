using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Moonlithe;

// Link, answer of GitHub, one action and its progress. The same for both programs.
public sealed class EnginePanel : StackPanel
{
    internal readonly TextBox Link=new(){MaxLength=512,FontSize=13};
    internal readonly Button Check=new(){Content="Проверить",Margin=new Thickness(8,0,0,0)},
        Action=new(){Visibility=Visibility.Collapsed,Margin=new Thickness(12,0,0,0),VerticalAlignment=VerticalAlignment.Center};
    internal readonly TextBlock Status=new();
    readonly ProgressBar bar=new(){Maximum=1,Visibility=Visibility.Collapsed,Margin=new Thickness(0,10,0,0)};
    readonly DockPanel top=new(),low=new(){Margin=new Thickness(0,10,0,0),MinHeight=36};
    CancellationTokenSource? cancel;
    // For a program with one source: no link, everything in one line.
    public bool Plain
    {
        set
        {
            if(!value || !Children.Contains(top))return;
            Children.Remove(top);top.Children.Remove(Check);
            Check.VerticalAlignment=VerticalAlignment.Center;Check.Margin=new Thickness(12,0,0,0);
            DockPanel.SetDock(Check,Dock.Right);low.Children.Insert(0,Check);low.Margin=default;
        }
    }
    // What the last check has found for the link in the field.
    internal (Release Release,ReleaseAsset Asset)? Found {get;private set;}
    internal bool Working=>cancel!=null;
    internal event Action? Checked,Accepted;

    public EnginePanel()
    {
        Ui.Icon(Check,"refresh");
        Status.SetResourceReference(StyleProperty,"Note");
        AutomationProperties.SetName(Link,"Ссылка GitHub");
        Link.ToolTip="Репозиторий, страница релиза или файл релиза на GitHub. Ссылка на репозиторий всегда ведёт к последней версии.";
        var field=new Grid();
        var sign=new Glyph{Kind="link",Width=15,Height=15,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(12,0,0,0)};
        sign.SetResourceReference(Glyph.ForegroundProperty,"Muted");
        Link.Padding=new Thickness(32,0,10,0);
        field.Children.Add(Link);field.Children.Add(sign);
        DockPanel.SetDock(Check,Dock.Right);top.Children.Add(Check);top.Children.Add(field);
        DockPanel.SetDock(Action,Dock.Right);low.Children.Add(Action);low.Children.Add(Status);
        Children.Add(top);Children.Add(low);Children.Add(bar);
        Check.Click+=(_,_)=>Checked?.Invoke();
        Action.Click+=(_,_)=>{if(cancel!=null)cancel.Cancel();else Accepted?.Invoke();};
        Link.KeyDown+=(_,e)=>{if(e.Key==Key.Enter && !Working){e.Handled=true;Checked?.Invoke();}};
        Link.TextChanged+=(_,_)=>{if(!Working)Forget();};
    }

    internal void Say(string text,string colour="Muted")
    {
        Status.Text=text;Status.SetResourceReference(TextBlock.ForegroundProperty,colour);
    }
    internal void Forget(){Found=null;Action.Visibility=Visibility.Collapsed;}
    internal void Offer(Release release,ReleaseAsset asset,string action,string text)
    {
        Found=(release,asset);
        Action.SetResourceReference(StyleProperty,"Primary");
        Action.Content=action;Ui.Icon(Action,"download");Action.Visibility=Visibility.Visible;
        Say(text,"Ink");
    }
    internal CancellationToken Begin(string text,bool stoppable,CancellationToken lifetime)
    {
        cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        Link.IsEnabled=Check.IsEnabled=false;
        Action.Visibility=stoppable?Visibility.Visible:Visibility.Collapsed;
        Action.SetResourceReference(StyleProperty,typeof(Button));
        Action.Content="Отменить";Ui.Icon(Action,"x");
        bar.Visibility=stoppable?Visibility.Visible:Visibility.Collapsed;bar.Value=0;
        Say(text);
        return cancel.Token;
    }
    internal void Progress(double part){if(Working){bar.Value=part;}}
    internal void End()
    {
        cancel?.Dispose();cancel=null;
        Link.IsEnabled=Check.IsEnabled=true;bar.Visibility=Visibility.Collapsed;Action.Visibility=Visibility.Collapsed;
    }
}
