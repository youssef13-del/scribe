using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;


namespace Scribe;

public partial class MainWindow
{
    record LineDelta(int Index, Line Before, Line After);
    record Revision(List<LineDelta> Changes, string BeforeNotes, string AfterNotes, DateTimeOffset At);
    readonly List<Revision> undoEdits = new(), redoEdits = new();

    void ChangeLines(List<LineDelta> changes, string? notes = null)
    {
        changes.RemoveAll(d => d.Before == d.After);
        if (changes.Count == 0 && (notes == null || notes == current.Notes))
            return;
        var step = new Revision(changes, current.Notes, notes ?? current.Notes, DateTimeOffset.UtcNow);
        redoEdits.Clear();
        undoEdits.Add(step);
        while (undoEdits.Count > 1 && (undoEdits.Count > 80 || undoEdits.Sum(r => r.Changes.Count) > 80000))
            undoEdits.RemoveAt(0);
        ApplyStep(step, true);
    }

    void ApplyStep(Revision step, bool forward)
    {
        int index = Lines.SelectedItem is Line selected ? current.Lines.IndexOf(selected) : -1;
        foreach (var d in step.Changes)
            current.Lines[d.Index] = forward ? d.After : d.Before;
        current.Notes = forward ? step.AfterNotes : step.BeforeNotes;
        if (step.Changes.Count > 0) RestartTranslations();
        dirty = true;
        if(Save())WriteJournal();
        RefreshLines();
        RefreshHistory();
        if (index >= 0 && rows.Contains(current.Lines[index]))
            Lines.SelectedItem = current.Lines[index];
    }

    void StepEdit(bool forward)
    {
        var source = forward ? redoEdits : undoEdits;
        if (!Saved || source.Count == 0)
            return;
        var step = source[^1];
        source.RemoveAt(source.Count - 1);
        (forward ? undoEdits : redoEdits).Add(step);
        ApplyStep(step, forward);
    }

    void ToggleHighlight()
    {
        if (Lines.SelectedItem is not Line line)
            return;
        int i = current.Lines.IndexOf(line);
        if (i >= 0)
            ChangeLines([new(i, line, line with { Highlight = !line.Highlight })]);
    }
    void EditorToolsClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string label, Action action, bool enabled, string shortcut = "")
        {
            var item = new MenuItem { Header = label, IsEnabled = enabled, InputGestureText = shortcut };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var line = Lines.SelectedItem as Line;
        Add("Undo", () => StepEdit(false), undoEdits.Count > 0, "Ctrl+Z");
        Add("Redo", () => StepEdit(true), redoEdits.Count > 0, "Ctrl+Y");
        menu.Items.Add(new Separator());
        Add("Revision history…",Revisions,!Busy && undoEdits.Count>0);
        Add("Search all transcripts…",()=>SearchAllClick(sender,e),!Busy,"Ctrl+K");
        Add("Label speakers…",LabelSpeakers,!Busy && Saved && File.Exists(current.AudioPath) && current.Lines.Count>0);
        Add("Open audio folder",()=>Process.Start(new ProcessStartInfo(current.Folder){UseShellExecute=true}),Saved && !Busy && File.Exists(current.AudioPath));
        Add("Find and replace…", ReplaceText, Saved && current.Lines.Count > 0, "Ctrl+H");
        Add(line?.Highlight == true ? "Remove highlight" : "Highlight line", ToggleHighlight, line != null, "Ctrl+L");
        Add("Annotate line…", () => EditSelected(false, true), line != null);
        Add("Play from selected line", () => PlayLine(line!), line != null && Playback.Visibility == Visibility.Visible);
        menu.Items.Add(new Separator());
        Add("Summarize offline…", Summary, Saved && !Busy && current.Lines.Count > 0);
        Add("Subtitles and waveform…", SubtitleStudio, Saved && !Busy && current.Lines.Count > 0);
        Add("Copy as paragraphs", () => CopyTranscript(EditorDocuments.Paragraphs(rows)), rows.Count > 0);
        Add("Export document…", () => ExportClick(sender, e), Saved, "Ctrl+S");
        menu.IsOpen = true;
    }

    void ReplaceText()
    {
        if (!Saved || current.Lines.Count == 0)
            return;
        var session = current;
        var dialog = new Window
        {
            Owner = this,
            Title = "Find and replace",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 455,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Background = Background,
            Foreground = Foreground,
            FontSize = 14
        };
        var panel = new StackPanel { Margin = new Thickness(20) };
        var search = new TextBox { Text = Find.Text, MaxLength = 500, Margin = new Thickness(0, 6, 0, 12) };
        var replace = new TextBox { MaxLength = 500, Margin = new Thickness(0, 6, 0, 10) };
        var exact = new CheckBox { Content = "Match case" };
        var hint = new TextBlock { Text = "Applies to all lines in this transcript.", Margin = new Thickness(0, 12, 0, 15), TextWrapping = TextWrapping.Wrap };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true });
        var apply = new Button { Content = "Replace all", IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(apply);
        foreach (var element in new UIElement[] { new TextBlock { Text = "Find" }, search, new TextBlock { Text = "Replace with" }, replace, exact, hint, buttons })
            panel.Children.Add(element);
        apply.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(search.Text))
            {
                search.Focus();
                return;
            }
            if (current != session)
            {
                dialog.Close();
                return;
            }
            var changes = new List<LineDelta>();
            for (int i = 0; i < session.Lines.Count; i++)
            {
                var old = session.Lines[i];
                var text = old.Text.Replace(search.Text, replace.Text, exact.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
                if (old.Text == text)
                    continue;
                if (string.IsNullOrWhiteSpace(text))
                {
                    hint.Text = "A line would become empty. Enter replacement text.";
                    return;
                }
                changes.Add(new(i, old, old with
                {
                    Text = text.Trim()
                }));
            }
            if (changes.Count == 0)
            {
                hint.Text = "No matching changes.";
                return;
            }
            ChangeLines(changes);
            Find.Clear();
            if (!dirty)
                Status.Text = changes.Count == 1 ? "Updated one line." : $"Updated {changes.Count} lines.";
            dialog.DialogResult = true;
        };
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { search.Focus(); search.SelectAll(); };
        ThemeDialog(dialog);
        dialog.ShowDialog();
    }

    CancellationTokenSource? waveRead;
    double[]? replayPeaks;
    readonly LineGeometry marker = new();
    bool seekAttached;
    async void EditorLoadedSession()
    {
        undoEdits.Clear();
        redoEdits.Clear();
        ReadJournal();
        replayPeaks = null;
        waveRead?.Cancel();
        Wave.Children.Clear();
        Wave.Cursor = Cursors.Arrow;
        Wave.ToolTip = null;
        if (!seekAttached)
        {
            seekAttached = true;
            Wave.Background = Brushes.Transparent;
            Wave.MouseLeftButtonDown += (_, _) =>
            {
                if (replayPeaks == null || Wave.ActualWidth < 1)
                    return;
                Timeline.Value = Timeline.Maximum * Math.Clamp(Mouse.GetPosition(Wave).X / Wave.ActualWidth, 0, 1);
            };
            Closed += (_, _) => waveRead?.Cancel();
        }
        if (Playback.Visibility != Visibility.Visible || job != null)
            return;
        var session = current;
        using var cts = waveRead = new CancellationTokenSource();
        try
        {
            var peaks = await Task.Run(() => ReadPeaks(session.AudioPath, cts.Token));
            if (cts.IsCancellationRequested || session != current || job != null)
                return;
            replayPeaks = peaks;
            Wave.Cursor = Cursors.Hand;
            Wave.ToolTip = "Click to seek";
            PaintReplayWave();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (!cts.IsCancellationRequested && session == current)
                Status.Text = "Waveform unavailable.";
        }
        finally { if (waveRead == cts) waveRead = null; }
    }

    static double[] ReadPeaks(string path, CancellationToken token)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.SequentialScan);
        // WaveSink always produces 16 kHz mono PCM with a 44-byte header.
        long count = (stream.Length - 44) / 2;
        if (count < 1)
            throw new InvalidDataException();
        stream.Position = 44;
        var peaks = new double[1600];
        short[] data = new short[32768];
        for (long start = 0; start < count; start += data.Length)
        {
            token.ThrowIfCancellationRequested();
            int n = (int)Math.Min(data.Length, count - start);
            stream.ReadExactly(MemoryMarshal.AsBytes(data.AsSpan(0, n)));
            for (int i = 0; i < n; i++)
            {
                var bucket = (int)((start + i) * peaks.Length / count);
                peaks[bucket] = Math.Max(peaks[bucket], Math.Abs((int)data[i]));
            }
        }
        double max = Math.Max(1000, peaks.Max());
        for (int i = 0; i < peaks.Length; i++)
            peaks[i] = Math.Sqrt(peaks[i] / max);
        return peaks;
    }

    void ReplayMarker()
    {
        if (replayPeaks == null || Timeline.Maximum <= 0)
            return;
        double x = Timeline.Value * Wave.ActualWidth / Timeline.Maximum;
        marker.StartPoint = new Point(x, 0);
        marker.EndPoint = new Point(x, Wave.ActualHeight);
    }

    bool PaintReplayWave()
    {
        if (job != null || replayPeaks == null || Wave.ActualWidth < 2)
            return false;
        Wave.Children.Clear();
        var geometry = new StreamGeometry();
        double middle = Wave.ActualHeight * .5;
        int bars = Math.Max(1, (int)(Wave.ActualWidth / 3));
        using (var g = geometry.Open())
        {
            for (int i = 0; i < bars; i++)
            {
                int first = i * replayPeaks.Length / bars;
                double level = replayPeaks[first];
                for (int j = first + 1; j < (i + 1) * replayPeaks.Length / bars; j++)
                    level = Math.Max(level, replayPeaks[j]);
                double h = Math.Max(1, middle * level);
                g.BeginFigure(new Point(1 + 3 * i, middle - h), false, false);
                g.LineTo(new Point(1 + 3 * i, middle + h), true, false);
            }
        }
        geometry.Freeze();
        if (PhrasePlay.IsEnabled && Timeline.Maximum > 0)
        {
            double scale = Wave.ActualWidth / Timeline.Maximum;
            var range = new System.Windows.Shapes.Rectangle
            {
                Width = Math.Max(3,(Timeline.SelectionEnd-Timeline.SelectionStart)*scale),
                Height = Wave.ActualHeight, Fill = (Brush)Resources["Accent"], Opacity = .22
            };
            Canvas.SetLeft(range,Timeline.SelectionStart*scale);
            Wave.Children.Add(range);
        }
        Wave.Children.Add(new System.Windows.Shapes.Path { Data = geometry, Stroke = (Brush)Resources["Accent"], StrokeThickness = 2, Opacity = .65 });
        Wave.Children.Add(new System.Windows.Shapes.Path { Data = marker, Stroke = Foreground, StrokeThickness = 2 });
        ReplayMarker();
        return true;
    }
}
