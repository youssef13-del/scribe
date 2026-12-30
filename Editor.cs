using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Scribe;

public partial class MainWindow
{
    readonly System.Collections.ObjectModel.ObservableCollection<Line> rows = new();
    int indexed, words;
    int scrollGeneration;
    void FollowNewest()
    {
        if (rows.Count == 0 || Follow.IsChecked != true)
            return;
        int generation = ++scrollGeneration;
        var host = Lines.Template.FindName("PART_ScrollViewer", Lines) as ScrollViewer;
        if (host == null && VisualTreeHelper.GetChildrenCount(Lines) > 0)
            host = (VisualTreeHelper.GetChild(Lines, 0) as Border)?.Child as ScrollViewer;
        if (host == null || !SystemParameters.ClientAreaAnimation)
        {
            Lines.ScrollIntoView(rows[^1]);
            return;
        }
        double from = host.VerticalOffset;
        var clock = Stopwatch.StartNew();
        void Frame(object? sender, EventArgs e)
        {
            if (generation != scrollGeneration || !Lines.IsVisible || Follow.IsChecked != true ||
               host.IsMouseCaptureWithin || rows.Count == 0)
            {
                CompositionTarget.Rendering -= Frame;
                return;
            }
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / 200);
            host.ScrollToVerticalOffset(from + (host.ScrollableHeight - from) * (1 - Math.Pow(1 - t, 3)));
            if (t >= 1)
            {
                CompositionTarget.Rendering -= Frame;
                Lines.ScrollIntoView(rows[^1]);
            }
        }
        CompositionTarget.Rendering += Frame;
    }
    static void Fade(UIElement element)
    {
        if (SystemParameters.ClientAreaAnimation)
            element.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.25, 1, TimeSpan.FromMilliseconds(155)));
    }
    void RefreshLines(bool added = false)
    {
        var q = Find.Text.Trim();
        var selected = Lines.SelectedItem;
        FindHint.Visibility = ShowIf(Find.Text.Length == 0);
        Stars.Content = starred ? "\u2605" : "\u2606";
        Stars.SetResourceReference(ForegroundProperty, starred ? "StarBrush" : "Muted");
        var visible = rows;
        if (!added)
        {
            scrollGeneration++;
            rows.Clear();
            indexed = words = 0;
        }
        int before = rows.Count;
        for (; indexed < current.Lines.Count; indexed++)
        {
            var line = current.Lines[indexed];
            if ((starred && !line.Star) || (!line.Display.Contains(q, StringComparison.CurrentCultureIgnoreCase) && !(line.Annotation ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase)))
                continue;
            words += Regex.Count(line.Text, @"\S+");
            rows.Add(line);
        }
        Lines.ItemsSource ??= rows;
        if (!added && selected != null)
            Lines.SelectedItem = selected;
        if (added && visible.Count > before)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (rows.Count == 0 || job == null)
                    return;
                FollowNewest();
                if (Lines.ItemContainerGenerator.ContainerFromIndex(rows.Count - 1) is UIElement row)
                    Fade(row);
            }, System.Windows.Threading.DispatcherPriority.Loaded);
        }
        Empty.Visibility = ShowIf(visible.Count == 0 && Draft.Visibility != Visibility.Visible);
        bool filtered = q.Length > 0 || starred;
        Count.Text = filtered ? $"{visible.Count} of {current.Lines.Count}" : words.ToString("N0") + " words";
        FileGlyph.Visibility = FileAction.Visibility = ShowIf(!Busy && !Saved && !filtered && Engine.Ready);
        EmptySurface.Visibility = ShowIf(!Saved && !Busy && !filtered);
        if (EmptySurface.Visibility == Visibility.Visible)
        {
            EmptyTitle.Foreground = System.Windows.Media.Brushes.White;
            EmptyHint.Foreground = (System.Windows.Media.Brush)Resources["AngelInk"];
        }
        else
        {
            EmptyTitle.SetResourceReference(ForegroundProperty,"Ink");
            EmptyHint.SetResourceReference(ForegroundProperty,"Muted");
        }
        ResetFilter.Visibility = ShowIf(filtered);
        TranscriptTools.Visibility = ShowIf(filtered || current.Lines.Count > 0);
        Count.Visibility = ShowIf(current.Lines.Count > 0);
        Edit.Visibility = ShowIf(current.Lines.Count > 0);
        EmptyTitle.Text = filtered ? "No matching lines" : job != null ? (importing ? "Transcribing file" : "Listening for speech") : Saved ? "No speech detected" : "Drop a recording here";
        EmptyHint.Text = filtered ? "Try another search or turn off the star filter." : job != null ? "Waiting for the first phrase." :
            Saved ? "Check your audio source and recording level." : Engine.Ready ?
            "Import a file, or choose a live source and press Record." : "Reinstall Scribe to restore local transcription.";
        Export.IsEnabled = Saved;
        Edit.IsEnabled = Lines.SelectedItem != null;
        Copy.IsEnabled = visible.Count > 0;
    }
    void ClearTranscriptFilters(object sender, RoutedEventArgs e)
    {
        starred = false;
        Find.Clear();
        RefreshLines();
        Lines.Focus();
    }
    void FindChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading)
            RefreshLines();
    }
    void LineSelected(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        Edit.IsEnabled = Lines.SelectedItem != null;
        var line = Lines.SelectedItem as Line;
        bool replay = Playback.Visibility == Visibility.Visible && !Busy;
        PhrasePlay.IsEnabled = replay && line != null && line.End > line.Start && line.Start < Timeline.Maximum;
        if (!replay)
        {
            if (Saved && !Busy && line != null) Status.Text = $"{line.Time} – {Session.Clock(line.End)}   ·   Audio was not saved for this session.";
            return;
        }
        if (phraseClock.IsEnabled) PauseReplay();
        Timeline.IsSelectionRangeEnabled = PhrasePlay.IsEnabled;
        if (line != null)
        {
            Timeline.SelectionStart = 0;
            Timeline.SelectionEnd = Math.Clamp(line.End,0,Timeline.Maximum);
            Timeline.SelectionStart = Math.Clamp(line.Start,0,Timeline.SelectionEnd);
            Timeline.Value = Timeline.SelectionStart;
            PhrasePlay.ToolTip = $"{line.Time} – {Session.Clock(line.End)}";
        }
        PaintReplayWave();
    }
    void StarsClick(object sender, RoutedEventArgs e)
    {
        starred = !starred;
        RefreshLines();
    }
    void StarLine(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is not Line line)
            return;
        var i = current.Lines.IndexOf(line);
        if (i < 0)
            return;
        ChangeLines([new(i, line, line with { Star = !line.Star })]);
    }
    void CopyClick(object sender, RoutedEventArgs e)
    {
        CopyTranscript(string.Join(Environment.NewLine, Lines.Items.Cast<Line>().Select(l => l.Display)));
    }
    void CopyTranscript(string text)
    {
        try
        {
            Clipboard.SetText(text);
            Status.Text = "Visible transcript copied.";
        }
        catch (System.Runtime.InteropServices.ExternalException) { Status.Text = "Clipboard busy. Try copying again."; }
    }
    async void ExportClick(object sender, RoutedEventArgs e)
    {
        if (!Saved)
            return;
        var dlg = new SaveFileDialog
        {
            FileName = string.Concat(current.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)),
            Filter = "Plain text|*.txt|SubRip subtitles|*.srt|WebVTT subtitles|*.vtt|Markdown with notes|*.md|Session data|*.json|Word document|*.docx|PDF document|*.pdf|Plain text with paragraphs|*.txt",
            AddExtension = true,
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(this) != true)
            return;
        var path = Path.GetFullPath(dlg.FileName);
        if (path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            Warn("Choose a location outside the session library to protect your original.");
            return;
        }
        var format = new[] { "txt", "srt", "vtt", "md", "json", "docx", "pdf", "paragraphs" }[dlg.FilterIndex - 1];
        if (format is "pdf" or "docx")
        {
            var snapshot = new Session { Title = current.Title, Notes = current.Notes, Lines = current.Lines.ToList() };
            Status.Text = "Preparing document…";
            try
            {
                await EditorDocuments.WriteAsync(path, format, snapshot);
            }
            catch (Exception ex) { Warn("Could not export the document. " + ex.Message); return; }
        }
        else
            try
            {
                Library.Write(path, format == "paragraphs" ? EditorDocuments.Paragraphs(current.Lines) : current.Export(format));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { Warn("Export failed. " + ex.Message); return; }
        Status.Text = "Exported to " + path;
    }
    void EditClick(object sender, RoutedEventArgs e) => EditSelected();
    void LineDouble(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject o)
            for (var node = o; node is Visual; node = VisualTreeHelper.GetParent(node))
            if (node is Button)
                return;
        EditSelected();
    }
    void NotesClick(object sender, RoutedEventArgs e) => EditSelected(true);
    void EditSelected(bool notes = false, bool annotate = false)
    {
        if (!Saved)
            return;
        var line = Lines.SelectedItem as Line;
        if (!notes && line == null)
            return;
        var original = current;
        var dialog = new Window
        {
            Title = notes ? "Session notes" : (annotate ? "Annotation \u00b7 " : "Edit transcript \u00b7 ") + line!.Time,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 520,
            Height = 380,
            MinWidth = 380,
            MinHeight = 320,
            FontSize = 15,
            Background = Background
        };
        var panel = new DockPanel { Margin = new Thickness(22) };
        var name = new TextBox { Text = line?.Speaker ?? "", MaxLength = 80, Margin = new Thickness(0, 6, 0, 14) };
        var body = new TextBox
        {
            Text = notes ? current.Notes : annotate ? line!.Annotation : line!.Text,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 6, 0, 14)
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "Save changes", Foreground = Brushes.White, Background = (Brush)Resources["Accent"] };
        buttons.Children.Add(new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(0, 0, 8, 0) });
        buttons.Children.Add(ok);
        ok.Click += (_, _) => { if (notes || annotate || !string.IsNullOrWhiteSpace(body.Text)) dialog.DialogResult = true; else body.Focus(); };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        void Top(UIElement el)
        {
            DockPanel.SetDock(el, Dock.Top);
            panel.Children.Add(el);
        }
        if (!notes && !annotate)
        {
            Top(new TextBlock { Text = "Speaker (optional)" });
            Top(name);
        }
        Top(new TextBlock { Text = notes ? "Notes" : annotate ? "Annotation" : "Transcript text" });
        panel.Children.Add(body);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => body.Focus();
        ThemeDialog(dialog);
        if (dialog.ShowDialog() != true || original != current)
            return;
        if (notes)
            ChangeLines([], body.Text);
        else
        {
            var i = current.Lines.IndexOf(line!);
            if (i < 0)
                return;
            var updated = annotate ? line! with
            {
                Annotation = body.Text.Trim()
            } : line! with
            {
                Text = Regex.Replace(body.Text.Trim(), @"\s+", " "),
                Speaker = name.Text.Trim()
            };
            ChangeLines([new(i, line!, updated)]);
        }

    }
    void FolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(root);
            Process.Start(new ProcessStartInfo(Saved ? current.Folder : root) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Warn("Cannot open the session folder. " + ex.Message);
        }
    }
    void DeleteClick(object sender, RoutedEventArgs e)
    {
        if (Busy || !Saved || !Confirm("Permanently delete this session, including its transcript, backup, notes and saved audio? Exported copies will remain."))
            return;
        waveRead?.Cancel();
        player.Close();
        var folder = current.Folder;
        if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _) || Path.GetDirectoryName(folder) != root ||
           File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Invalid session directory.");
        foreach (var file in new[] { "source.json", "audio.wav", "speech.jsonl", "transcript.txt", "session.bak", "session.json" })
            File.Delete(Path.Combine(folder, file));
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
        sessions.Remove(current);
        LoadSession(new());
    }
    readonly System.Windows.Threading.DispatcherTimer phraseClock = new() { Interval = TimeSpan.FromMilliseconds(25) };
    double phraseEnd;

    void StopPhrase()
    {
        phraseClock.Stop();
        phraseClock.Tick -= CheckPhrase;
        if (PhrasePlay != null) PhrasePlay.Content = "Play phrase";
    }
    void PauseReplay()
    {
        StopPhrase();
        player.Pause();
        playing = false;
        Play.Content = "Play";
    }
    void CheckPhrase(object? sender, EventArgs args)
    {
        if (player.Position.TotalMilliseconds < phraseEnd) return;
        PauseReplay();
        Timeline.Value = phraseEnd;
    }
    void ReplayPhrase(object sender, RoutedEventArgs e)
    {
        if (phraseClock.IsEnabled) { PauseReplay(); return; }
        if (!PhrasePlay.IsEnabled || Lines.SelectedItem is not Line line || Busy) return;
        Timeline.Value = line.Start;
        player.Position = TimeSpan.FromMilliseconds(Timeline.Value);
        phraseEnd = Math.Min(line.End,Timeline.Maximum);
        player.Play();
        playing = true;
        Play.Content = "Pause";
        PhrasePlay.Content = "Stop phrase";
        phraseClock.Tick += CheckPhrase;
        phraseClock.Start();
    }
    void PlayClick(object sender, RoutedEventArgs e)
    {
        if (playing)
        {
            PauseReplay();
        }
        else
        {
            player.Play();
            playing = true;
            Play.Content = "Pause";
        }
    }
    void SeekLine(object sender, RoutedEventArgs e)
    {
        if (Playback.Visibility != Visibility.Visible)
        {
            Status.Text = "Replay requires a finished session with saved audio.";
            return;
        }
        if (((Button)sender).DataContext is not Line line)
            return;
        PlayLine(line);
    }
    void PlayLine(Line line)
    {
        StopPhrase();
        Lines.SelectedItem = line;
        Timeline.Value = line.Start;
        if (!playing)
            PlayClick(Play, new RoutedEventArgs());
    }
    void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading)
            return;
        ReplayMarker();
        PositionText.Text = Session.Clock((int)e.NewValue);
        if (!ticking)
        {
            if (phraseClock.IsEnabled) PauseReplay();
            player.Position = TimeSpan.FromMilliseconds(e.NewValue);
        }
    }
    void SetSpeed()
    {
        if (Speed.SelectedIndex >= 0)
            player.SpeedRatio = new[] { .75, 1, 1.25, 1.5, 2 }[Speed.SelectedIndex];
    }
    void SpeedChanged(object sender, SelectionChangedEventArgs e) => SetSpeed();
    void Keys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 && Keyboard.Modifiers == ModifierKeys.None && !TitleBox.IsReadOnly)
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && TitleBox.IsKeyboardFocusWithin)
        {
            Keyboard.ClearFocus();
            if (Save())
                RefreshHistory();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (Find.IsKeyboardFocusWithin || starred)
            {
                ClearTranscriptFilters(sender, e);
                e.Handled = true;
            }
            else if (Filter.IsKeyboardFocusWithin)
            {
                Filter.Clear();
                e.Handled = true;
            }
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;
        if (e.IsRepeat && e.Key is Key.R or Key.P or Key.N or Key.O or Key.S)
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Z when Keyboard.FocusedElement is not TextBox:
                StepEdit(false);
                break;
            case Key.Y when Keyboard.FocusedElement is not TextBox:
                StepEdit(true);
                break;
            case Key.H:
                ReplaceText();
                break;
            case Key.L:
                ToggleHighlight();
                break;
            case Key.N:
                NewClick(sender, e);
                break;
            case Key.R:
                RecordClick(sender, e);
                break;
            case Key.O:
                ImportClick(sender, e);
                break;
            case Key.S:
                ExportClick(sender, e);
                break;
            case Key.F:
                if (TranscriptTools.IsVisible)
                {
                    Find.Focus();
                    Find.SelectAll();
                }
                else
                {
                    if (shelfHidden)
                        ToggleShelf(sender, e);
                    Filter.Focus();
                    Filter.SelectAll();
                }
                break;
            case Key.P:
                PauseClick(sender, e);
                break;
            default:
                return;
        }
        e.Handled = true;
    }
    void HelpClick(object sender, RoutedEventArgs e) => MessageBox.Show(this,
        "F2    Rename session\nEsc    Clear filters\nCtrl+B    Toggle library\nCtrl+N    New session\nCtrl+O    Import audio or video\nCtrl+R    Record / stop\nCtrl+P    Pause / resume\nCtrl+F    Find text\nCtrl+S    Export full transcript\nCtrl+H    Replace text\nCtrl+Z / Ctrl+Y    Undo / redo\nCtrl+L    Highlight selected line\n\n" +
        "Select computer audio to transcribe whatever plays through the default output. Choose Microphone for the default input. Obtain permission before recording others.\n\n" +
        "Choose Save audio before recording or importing for replay. Click a timestamp to listen. Double-click text to correct it or add a speaker. Copy respects search and star filters.\n\n" +
        "Transcription runs on this PC and detects the spoken language automatically. Recognition can lag behind speech. Review the text and subtitle timing before sharing.", "Scribe \u00b7 Quick guide");
}
