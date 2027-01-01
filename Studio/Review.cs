using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
namespace Scribe;

public partial class MainWindow
{
    internal static string Brief(IEnumerable<Line> source)
    {
        var lines=source.Where(l=>l.Text.Trim().Length>0).ToArray();
        var terms = new Regex(@"[\p{L}\p{N}]{4,}");
        string[] Terms(Line l) => terms.Matches(l.Text.ToLowerInvariant()).Select(m=>m.Value).Distinct().ToArray();
        var counts=lines.SelectMany(Terms).CountBy(x=>x).ToDictionary(p=>p.Key,p=>p.Value);
        double Score(Line l)
        {
            var t=Terms(l);
            return (l.Highlight || l.Star ? 1000 : 0) + t.Sum(x=>Math.Log(counts[x]+1))/Math.Sqrt(t.Length+1);
        }
        var result=new StringBuilder();
        void Section(string heading,IEnumerable<Line> items)
        {
            result.AppendLine(heading);
            foreach (var l in items) result.AppendLine($"{l.Time}  {l.Display}");
            result.AppendLine();
        }
        Section("Key excerpts",lines.OrderByDescending(Score).Take(5).OrderBy(l=>l.Start));
        Section("Possible decisions",lines.Where(l=>Regex.IsMatch(l.Text,@"\b(decided|agreed|approved|retenu|décidé|قررنا|اتفقنا)\b",RegexOptions.IgnoreCase)).Take(12));
        Section("Possible actions",lines.Where(l=>Regex.IsMatch(l.Text,@"\b(will|must|need to|follow up|todo|doit|devons|il faut|يجب|لازم)\b",RegexOptions.IgnoreCase)).Take(12));
        return result.ToString().Trim();
    }

    void Summary()
    {
        var text=Brief(current.Lines);
        if (Confirm(text + "\n\nAppend this extractive summary to notes?"))
            ChangeLines([], (current.Notes + "\n\n" + text).Trim());
    }

    sealed class Subtitle
    {
        public int Start { get; set; }
        public int End { get; set; }
        public string Speaker { get; set; } = "";
        public string Text { get; set; } = "";
        public Line Build() => new(Start, End, Text.Trim(), Speaker.Trim());
        public static Subtitle From(Line l) => new() { Start=l.Start,End=l.End,Speaker=l.Speaker,Text=l.Text };
    }

    static PointCollection Peaks(string path,CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        stream.Position=44;
        int stride=(int)Math.Max(1,(stream.Length-44)/2/1000);
        var bytes=new byte[65536];
        var points=new PointCollection();
        int count=0, peak=0;
        int n;
        while ((n=stream.ReadAtLeast(bytes,bytes.Length,false))>0)
        {
            token.ThrowIfCancellationRequested();
            for(int i=0;i+1<n;i+=2)
            {
                peak=Math.Max(peak,Math.Abs((int)BitConverter.ToInt16(bytes,i)));
                if (++count<stride) continue;
                double x=points.Count/2, y=Math.Sqrt(peak/32768.0);
                points.Add(new Point(x,1-y));
                points.Add(new Point(x,1+y));
                count=peak=0;
            }
        }
        points.Freeze();
        return points;
    }

    void SubtitleStudio()
    {
        var original=current;
        var dlg=new Window { Owner=this, Title="Subtitles • times in milliseconds", Width=960,Height=620,WindowStartupLocation=WindowStartupLocation.CenterOwner };
        var layout=new DockPanel { Margin=new Thickness(14) };
        var toolbar=new WrapPanel();
        var status=new TextBlock { Margin=new Thickness(4),TextWrapping=TextWrapping.Wrap,Text="Edit cue times and text. Export saves a separate subtitle file." };
        var grid=new DataGrid { AutoGenerateColumns=false,CanUserSortColumns=false,CanUserAddRows=false,SelectionUnit=DataGridSelectionUnit.FullRow,SelectionMode=DataGridSelectionMode.Single };
        foreach(var name in new[]{"Start","End","Speaker","Text"})
            grid.Columns.Add(new DataGridTextColumn { Header=name,Binding=new System.Windows.Data.Binding(name),Width=name=="Text"?new DataGridLength(1,DataGridLengthUnitType.Star):new DataGridLength(115) });
        var rows=original.Lines.Select(Subtitle.From).ToList();
        grid.ItemsSource=rows;
        var wave=new Polyline { Height=85, Stroke=Brushes.DodgerBlue,Stretch=Stretch.Fill,StrokeThickness=1.1 };
        var hit=new Border { Background=Brushes.Transparent, Child=wave };
        bool audio=File.Exists(original.AudioPath);
        using var cancel=new CancellationTokenSource();
        if (audio)
        {
            dlg.Loaded+=async (_,_)=>{
                try { wave.Points=await Task.Run(()=>Peaks(original.AudioPath,cancel.Token)); }
                catch(Exception e) { status.Text=e.Message; }
            };
            hit.MouseLeftButtonDown+=(_,e)=>{
                var at=e.GetPosition(hit).X/Math.Max(1,hit.ActualWidth)*original.Duration;
                var row=rows.MinBy(x=>Math.Abs(x.Start-at));
                if(row!=null) { grid.SelectedItem=row; grid.ScrollIntoView(row); Timeline.Value=row.Start; }
            };
            DockPanel.SetDock(hit,Dock.Top);
            layout.Children.Add(hit);
        }
        Button Tool(string name,Action action)
        {
            var button=new Button { Content=name,Margin=new Thickness(3),Padding=new Thickness(9,5,9,5) };
            button.Click+=(_,_)=>{
                try
                {
                    if(!grid.CommitEdit(DataGridEditingUnit.Cell,true) || !grid.CommitEdit(DataGridEditingUnit.Row,true))
                        throw new InvalidDataException("Correct invalid cells first.");
                    action();
                }
                catch(Exception ex) { status.Text=ex.Message; }
            };
            toolbar.Children.Add(button);
            return button;
        }
        List<Line> ValidateCues()
        {
            var cues=rows.Select(r=>r.Build()).ToList();
            int end=0;
            foreach(var c in cues)
            {
                if(c.Start<end || c.End<=c.Start || c.Text.Length==0 || c.End>Math.Max(original.Duration,original.Lines.Max(l=>l.End))+1000)
                    throw new InvalidDataException($"Invalid, empty or overlapping cue at {c.Start} ms.");
                end=c.End;
            }
            return cues.Count>0 ? cues : throw new InvalidDataException("No cues.");
        }
        Tool("Play cue",()=>{
            if(grid.SelectedItem is not Subtitle r || r.Start<0 || r.End<=r.Start) return;
            StopPhrase();
            Timeline.Value=r.Start;
            EnsurePlayback();
            player.Position=TimeSpan.FromMilliseconds(r.Start);
            phraseEnd=Math.Min(r.End,Timeline.Maximum);
            player.Play();
            playing=true;
            Play.Content="Pause";
            phraseClock.Tick+=CheckPhrase;
            phraseClock.Start();
        }).IsEnabled=audio;
        Tool("Join next",()=>{
            int i=grid.SelectedIndex;
            if(i<0 || i+1>=rows.Count) return;
            if(rows[i].Speaker!=rows[i+1].Speaker) throw new InvalidDataException("Match the speakers before joining cues.");
            rows[i].Text+=" "+rows[i+1].Text.TrimStart();
            rows[i].End=rows[i+1].End;
            rows.RemoveAt(i+1);
            grid.Items.Refresh();
        });
        Tool("Split",()=>{
            int i=grid.SelectedIndex;
            if(i<0) return;
            var r=rows[i];
            int cut=r.Text.IndexOf(' ',r.Text.Length/2);
            if(cut<1 || r.End-r.Start<2) throw new InvalidDataException("Choose a longer cue.");
            var next=Subtitle.From(r.Build());
            next.Start=r.End=r.Start+(r.End-r.Start)/2;
            next.Text=r.Text[(cut+1)..].Trim();
            r.Text=r.Text[..cut];
            rows.Insert(i+1,next);
            grid.Items.Refresh();
        });
        Tool("Export…",()=>{
            var result=new Session { Lines=ValidateCues() };
            var save=new SaveFileDialog { Filter="SubRip|*.srt|WebVTT|*.vtt|Word or cue JSON|*.json" };
            if(save.ShowDialog(dlg)==true) Library.Write(save.FileName,result.Export(save.FilterIndex switch {1=>"srt",2=>"vtt",_=>"json"}));
        });
        var apply=Tool("Apply edits",()=>{
            var cues=ValidateCues();
            if(original!=current || cues.Count!=original.Lines.Count) throw new InvalidDataException("Export changed segmentation separately.");
            ChangeLines(original.Lines.Select((l,i)=>new LineDelta(i,l,l with { Start=cues[i].Start,End=cues[i].End,Speaker=cues[i].Speaker,Text=cues[i].Text })).ToList());
            dlg.Close();
        });
        var labels=Tool("Apply speakers",()=>{
            if (current!=original) return;
            var changes = new List<LineDelta>();
            int word=0;
            for(int i=0;i<original.Lines.Count;i++)
            {
                var l=original.Lines[i];
                while(word<rows.Count && rows[word].End<=l.Start) word++;
                if(l.Speaker.Length>0) continue;
                var best=rows.Skip(word).TakeWhile(r=>r.Start<l.End)
                    .Where(r=>r.Speaker.Length>0).GroupBy(r=>r.Speaker)
                    .MaxBy(group=>group.Sum(r=>Math.Max(0,Math.Min(r.End,l.End)-Math.Max(r.Start,l.Start))));
                if(best!=null) changes.Add(new(i,l,l with { Speaker=best.Key }));
            }
            ChangeLines(changes);
            status.Text=$"Labeled {changes.Count} transcript lines. Existing names were preserved.";
        });
        labels.IsEnabled=false;
        var gpu=new CheckBox { Content="CUDA",Margin=new Thickness(6),IsEnabled=audio };
        var speakers=new CheckBox { Content="Diarize",Margin=new Thickness(6),IsEnabled=audio };
        toolbar.Children.Add(gpu);
        toolbar.Children.Add(speakers);
        Tool("Refine to words",async ()=>{
            if(MessageBox.Show(dlg,"Replace this working grid with a local word pass? The saved transcript stays intact.","Refine",MessageBoxButton.OKCancel)!=MessageBoxResult.OK) return;
            toolbar.IsEnabled=grid.IsEnabled=false;
            status.Text="Processing saved audio locally. Close to cancel.";
            try
            {
                var words=await Refinement.Run(original.AudioPath,gpu.IsChecked==true,speakers.IsChecked==true,cancel.Token);
                if(cancel.IsCancellationRequested) return;
                rows=words.Select(Subtitle.From).ToList();
                grid.ItemsSource=rows;
                apply.IsEnabled=false;
                labels.IsEnabled=words.Any(w=>w.Speaker.Length>0);
                status.Text="Word timings ready. Join words into cues or export directly.";
            }
            catch(Exception e) { status.Text=e.Message; }
            finally { toolbar.IsEnabled=grid.IsEnabled=true; }
        }).IsEnabled=audio;
        DockPanel.SetDock(toolbar,Dock.Top);
        DockPanel.SetDock(status,Dock.Bottom);
        layout.Children.Add(toolbar);
        layout.Children.Add(status);
        layout.Children.Add(grid);
        dlg.Content=layout;
        dlg.Closed+=(_,_)=>{ cancel.Cancel(); if(phraseClock.IsEnabled) PauseReplay(); };
        ThemeDialog(dlg);
        dlg.ShowDialog();
    }
}
