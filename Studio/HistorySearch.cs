using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Scribe;

public partial class MainWindow
{
    sealed record Hit(Session Session,Line Phrase)
    {
        public override string ToString() => $"{Phrase.Time}    {Session.Title}    ·    {Phrase.Display}";
    }
    internal static IEnumerable<(Session Session, Line Phrase)> MatchesAcross(IEnumerable<Session> library,string q,CancellationToken token)
    {
        if(string.IsNullOrWhiteSpace(q)) yield break;
        foreach(var item in library)
            foreach(var l in item.Lines)
            {
                token.ThrowIfCancellationRequested();
                if(l.Text.Contains(q,StringComparison.OrdinalIgnoreCase) || l.Speaker.Contains(q,StringComparison.OrdinalIgnoreCase)
                    || l.Annotation.Contains(q,StringComparison.OrdinalIgnoreCase)) yield return (item,l);
            }
    }
    Window Sheet(string name,Panel content)
    {
        var w=new Window { Title=name, Owner=this, Width=Math.Min(720,SystemParameters.WorkArea.Width),
            Height=Math.Min(485,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=content };
        ThemeDialog(w);
        w.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();};
        return w;
    }
    ListBox ChoiceList()
    {
        var list=new ListBox { Background=(Brush)Resources["Paper"], Foreground=(Brush)Resources["Ink"],
            BorderBrush=(Brush)Resources["Edge"],FontSize=14,Margin=new Thickness(0,12,0,12) };
        var style=new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(9,8,9,8)));
        foreach(var prop in new[]{ListBoxItem.IsSelectedProperty,UIElement.IsMouseOverProperty})
        {
            var trigger=new Trigger { Property=prop, Value=true };
            trigger.Setters.Add(new Setter(Control.ForegroundProperty,Brushes.Black));
            trigger.Setters.Add(new Setter(Control.BackgroundProperty,Brushes.LightGray));
            style.Triggers.Add(trigger);
        }
        list.ItemContainerStyle=style;
        return list;
    }
    async void SearchAllClick(object sender,RoutedEventArgs args)
    {
        if(Busy || !Save())return;
        var panel=new DockPanel { Margin=new Thickness(20) };
        var dialog=Sheet("Search all transcripts",panel);
        var query=new TextBox { MaxLength=160,Text=Filter.Text,ToolTip="Phrase, speaker or annotation" };
        var caption=new TextBlock { Text="Search for a phrase, speaker or annotation.",VerticalAlignment=VerticalAlignment.Center };
        var open=new Button { Content="Go to phrase",IsDefault=true,IsEnabled=false };
        var list=ChoiceList();
        var footer=new DockPanel();
        DockPanel.SetDock(query,Dock.Top);DockPanel.SetDock(footer,Dock.Bottom);DockPanel.SetDock(open,Dock.Right);
        footer.Children.Add(open);footer.Children.Add(caption);
        panel.Children.Add(query);panel.Children.Add(footer);panel.Children.Add(list);
        var library=sessions.ToArray();
        CancellationTokenSource? pending=null;
        async Task Refresh()
        {
            pending?.Cancel();
            using var request=pending=new CancellationTokenSource();
            var token=request.Token;
            var q=query.Text.Trim();
            list.ItemsSource=null;
            caption.Text=q.Length==0?"Search for a phrase, speaker or annotation.":"Searching…";
            try
            {
                if(q.Length==0)return;
                await Task.Delay(160,token);
                var hits=await Task.Run(()=>MatchesAcross(library,q,token).Take(301).Select(x=>new Hit(x.Session,x.Phrase)).ToList(),token);
                if(token.IsCancellationRequested)return;
                caption.Text=hits.Count>300?"First 300 matches. Refine your search.":$"{hits.Count} matching phrases";
                list.ItemsSource=hits.Take(300).ToList();
                if(hits.Count>0)list.SelectedIndex=0;
            }
            catch(OperationCanceledException) { }
            catch(InvalidOperationException){caption.Text="The library changed. Search again."; }
            finally { if(pending==request)pending=null; }
        }
        query.TextChanged+=async (_,_)=>await Refresh();
        dialog.Closed+=(_,_)=>pending?.Cancel();
        dialog.Loaded+=async (_,_)=>{query.Focus();query.SelectAll();await Refresh();};
        list.SelectionChanged+=(_,_)=>open.IsEnabled=list.SelectedItem is Hit;
        open.Click+=(_,_)=>dialog.DialogResult=true;
        list.MouseDoubleClick+=(_,_)=>{if(open.IsEnabled)dialog.DialogResult=true;};
        if(dialog.ShowDialog()!=true || list.SelectedItem is not Hit hit || Busy || !sessions.Contains(hit.Session))return;
        Filter.Clear();
        LoadSession(hit.Session);
        Lines.SelectedItem=hit.Phrase;
        Lines.ScrollIntoView(hit.Phrase);
        Lines.Focus();
        await Dispatcher.InvokeAsync(()=>Lines.ScrollIntoView(hit.Phrase));
    }

    sealed record Journal(string Fingerprint,List<Revision> Undo,List<Revision> Redo);
    string JournalFile=>Path.Combine(current.Folder,"revisions.json");
    string Fingerprint()=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new {current.Lines,current.Notes})));
    void WriteJournal()
    {
        if(!Saved || Busy)return;
        try
        {
            Library.CheckSessionFiles(current.Folder);
            string json=JsonSerializer.Serialize(new Journal(Fingerprint(),undoEdits,redoEdits));
            if(Encoding.UTF8.GetByteCount(json)>16000000)
            {
                File.Delete(JournalFile);
                Status.Text="Edit history is too large to save. Undo remains available until you leave.";
                return;
            }
            Library.Write(JournalFile,json);
        }
        catch(Exception ex){Status.Text="Could not save edit history. "+ex.Message;}
    }
    void ReadJournal()
    {
        if(!Saved || Busy || !File.Exists(JournalFile))return;
        try
        {
            Library.CheckSessionFiles(current.Folder);
            if(new FileInfo(JournalFile).Length>16000000)return;
            var j=JsonSerializer.Deserialize<Journal>(File.ReadAllText(JournalFile));
            if(j==null || j.Fingerprint!=Fingerprint() || j.Undo.Count+j.Redo.Count>80)return;
            foreach(var change in j.Undo.Concat(j.Redo))
            {
                if(change.BeforeNotes==null || change.AfterNotes==null)return;
                foreach(var d in change.Changes)
                    if(d.Index<0 || d.Index>=current.Lines.Count || !Valid(d.Before) || !Valid(d.After)) return;
            }
            undoEdits.AddRange(j.Undo);redoEdits.AddRange(j.Redo);
        }
        catch(Exception){Status.Text="Edit history unavailable. The transcript is unchanged.";}
        static bool Valid(Line l)=> l is { Text:not null,Annotation:not null,Speaker:not null,Start:>=0 } && l.End>=l.Start;
    }
    void Revisions()
    {
        var panel=new DockPanel { Margin=new Thickness(18) };
        var dialog=Sheet("Revision history",panel);
        var list=ChoiceList();
        var restore=new Button {Content="Restore to before this edit",IsEnabled=false};
        var preview=new TextBox { IsReadOnly=true,TextWrapping=TextWrapping.Wrap,Height=115,Margin=new Thickness(0,0,0,12),VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        DockPanel.SetDock(restore,Dock.Bottom); DockPanel.SetDock(preview,Dock.Bottom);
        panel.Children.Add(restore);panel.Children.Add(preview);panel.Children.Add(list);
        foreach(var step in undoEdits.AsEnumerable().Reverse())
            list.Items.Add($"{step.At.ToLocalTime():g}    {(step.Changes.Count==0?"Notes":step.Changes.Count+" line(s)")}    {step.Changes.FirstOrDefault()?.Before.Time}");
        list.SelectionChanged+=(_,_)=>{
            if(list.SelectedIndex<0)return;
            var r=undoEdits[^(list.SelectedIndex+1)];
            var first=r.Changes.FirstOrDefault();
            preview.Text="Before\n"+(first?.Before.Display??r.BeforeNotes)+"\nAfter\n"+(first?.After.Display??r.AfterNotes);
            restore.IsEnabled=true;
        };
        restore.Click+=(_,_)=>dialog.DialogResult=true;
        list.SelectedIndex=0;
        if(dialog.ShowDialog()!=true)return;
        var target=current.Lines.ToArray();
        string notes=current.Notes;
        foreach(var r in undoEdits.AsEnumerable().Reverse().Take(list.SelectedIndex+1))
        {
            foreach(var d in r.Changes)target[d.Index]=d.Before;
            notes=r.BeforeNotes;
        }
        ChangeLines(target.Select((l,i)=>new LineDelta(i,current.Lines[i],l)).ToList(),notes);
    }
}
