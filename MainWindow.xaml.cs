using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Scribe;

public partial class MainWindow : Window
{
    readonly string root;
    List<Session> sessions = new();
    Session current = new();
    Recording? job;
    volatile string draft = "";
    Task? warmup;
    Engine.Live? standby;
    bool closed;
    async Task WarmUp()
    {
        try
        {
            await Engine.VerifyAsync("auto", default);
            if (closed || job != null)
                return;
            standby = new Engine.Live(threads: preferences.Cpu);
            _ = ExpireStandby(standby);
        }
        catch (Exception) { /* Prepare reports failures when recording is requested. */ }
    }
    async Task ExpireStandby(Engine.Live worker)
    {
        await Task.Delay(TimeSpan.FromSeconds(60));
        if (standby == worker)
        {
            standby = null;
            worker.Dispose();
        }
    }
    CancellationTokenSource? setup;
    bool loading = true, starred, closeWhenDone, playing, ticking, dirty, importing;
    string? lastError;
    readonly MediaPlayer player = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer debounce = new() { Interval = TimeSpan.FromMilliseconds(550) };
    internal double MiniLevel;
    readonly float[] levels = new float[200];
    bool Busy => job != null || setup != null;
    bool Saved => current.Folder != "";
    static Visibility ShowIf(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;
    public MainWindow(string? storage = null)
    {
        root = storage ?? Library.Root;
        InitializeComponent();
        if (storage == null) Loaded += (_, _) => ConfigureBackground();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        SizeChanged += (_, e) =>
        {
            var scale = Math.Min(1, Math.Min((e.NewSize.Width - 16) / 1004, (e.NewSize.Height - 40) / 650));
            ((FrameworkElement)Content).LayoutTransform = new ScaleTransform(Math.Max(.7, scale), Math.Max(.7, scale));
        };
        Speed.ItemsSource = new[] { "0.75×", "1×", "1.25×", "1.5×", "2×" };
        Speed.SelectedIndex = 1;
        sessions = Library.Load(root, out var damaged);
        player.MediaEnded += (_, _) => { StopPhrase(); player.Stop(); playing = false; Play.Content = "Play"; Timeline.Value = 0; };
        player.MediaFailed += (_, e) => { StopPhrase(); playing = false; Play.Content = "Play"; Status.Text = "Playback unavailable. " + e.ErrorException.Message; };
        timer.Tick += Tick;
        debounce.Tick += (_, _) => { debounce.Stop(); if (Save()) RefreshHistory(); };
        timer.Start();
        Lines.PreviewMouseWheel += (_, e) => { if (job != null && e.Delta > 0) Follow.IsChecked = false; };
        Follow.Checked += (_, _) => FollowNewest();
        Loaded += (_, _) => Fade((FrameworkElement)Content);
        if (storage == null)
            Loaded += (_, _) => warmup ??= WarmUp();
        Closed += (_, _) => { timer.Stop(); StopTranslation(); StopPhrase(); debounce.Stop(); player.Close(); closed = true; standby?.Dispose(); standby = null; };
        AddHandler(Button.PreviewMouseDownEvent, new MouseButtonEventHandler(PressMotion), true);

        StudioInit();
        Loaded += (_,_) => ArcadePlayback();
        ArcadeSky.IsVisibleChanged += (_,_) => ArcadePlayback();
        IsVisibleChanged += (_,_) => ArcadePlayback();
        StateChanged += (_,_) => ArcadePlayback();
        Closed += (_,_) => arcadeClock.Stop();
        AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,args)=>{
            if (args.OriginalSource is Button b && b!=Record && b!=Pause && b!=Export) SoundCue(false);
        }),true);
        SetupLanguages();
        LoadSession(new Session());
        if (damaged > 0)
            Status.Text = $"{damaged} session file(s) unreadable. Loaded backup copies where available.";
    }
    static void PressMotion(object sender, MouseButtonEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation)
            return;
        var node = e.OriginalSource as DependencyObject;
        while (node is Visual && node is not Button)
            node = VisualTreeHelper.GetParent(node);
        if (node is not Button b || b.Template.FindName("bg", b) is not Border bg)
            return;
        var scale = new ScaleTransform();
        bg.RenderTransform = scale;
        var motion = new System.Windows.Media.Animation.DoubleAnimation(.96, TimeSpan.FromMilliseconds(85)) { AutoReverse = true };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, motion);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, motion);
    }
    public void Warn(string message)
    {
        Status.Text = message;
        MessageBox.Show(this, message, "Scribe", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    bool Confirm(string message) => MessageBox.Show(this, message, "Scribe", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    void ShowDraft(string text)
    {
        draft = text;
        var snapshot = Follow.IsChecked == true && !starred && Find.Text.Length == 0 ? text : "";
        if (Draft.Text == snapshot)
            return;
        Draft.Text = snapshot;
        Draft.Visibility = ShowIf(snapshot.Length > 0);
        Empty.Visibility = ShowIf(rows.Count == 0 && snapshot.Length == 0);
    }

    void Tick(object? sender, EventArgs e)
    {
        if (job != null)
        {
            Timer.Text = Session.Clock(job.Elapsed);
            var warning = !importing && job.Options.Monitor && !job.Paused && !job.Stopped ? job.Health.Message : "";
            HealthNotice.Text=warning;
            HealthNotice.Visibility=ShowIf(warning.Length>0);
            ShowDraft(draft);
            Array.Copy(levels, 1, levels, 0, levels.Length - 1);
            levels[^1] = Math.Max(job.Level, levels[^2] * .74f);
            job.Level = 0;
            MiniLevel=job.Paused || job.Stopped ? 0 : levels[^1];
            LiveAngel.SetAudio((float)MiniLevel);

            State.Text = job.Stopped ? "Finishing…" : job.Paused ? "Paused" : importing ? "Importing" : job.Elapsed == 0 ? "Connecting…" : "Listening";
            if (importing && !job.Stopped && job.MediaDuration > 0)
            {
                var progress = Math.Min(99, job.Processed * 100L / job.MediaDuration);
                FileProgress.Value = progress;
                FileProgress.Visibility = Visibility.Visible;
                State.Text = (job.Paused ? "Paused " : "Transcribing ") + progress + "%";
                Status.Text = $"{current.Source}   ·   {Session.Clock(job.Processed)} of {Session.Clock(job.MediaDuration)}";
            }
            else if (!importing && job.Pending > 0)
                State.Text += $"  \u00b7  {Math.Max(0, job.Elapsed - job.Processed) / 1000.0:0.0}s behind";
            if (batchCount > 1)
                State.Text = $"{batchIndex}/{batchCount}  " + State.Text;
            PaintWave();
        }
        StudioTick();
        if (playing && !Timeline.IsMouseCaptureWithin)
        {
            ticking = true;
            Timeline.Value = player.Position.TotalMilliseconds;
            ticking = false;
        }
    }
    void WaveSize(object sender, SizeChangedEventArgs e) => PaintWave();
    void PaintWave()
    {
        if (PaintReplayWave())
            return;
        int n = job == null ? 0 : Math.Min(levels.Length, (int)(Wave.ActualWidth / 6));
        if (n != Wave.Children.Count)
            Wave.Children.Clear();
        for (int i = 0; i < n; i++)
        {
            var h = job == null ? 3 : 3 + levels[levels.Length - n + i] * 50;
            if (i == Wave.Children.Count)
            {
                var rect = new System.Windows.Shapes.Rectangle { RadiusX = 0, RadiusY = 0, Width = 4, Fill = (Brush)Resources["Link"] };
                Canvas.SetLeft(rect, i * 6);
                Wave.Children.Add(rect);
            }
            var bar = (FrameworkElement)Wave.Children[i];
            bar.Height = 54;
            bar.Opacity = job == null ? .29 : .88;
            ((System.Windows.Shapes.Rectangle)bar).Fill = h>51 ? Brushes.DarkOrange : (Brush)Resources["Link"];
            Canvas.SetTop(bar, 1);
            bar.RenderTransformOrigin = new Point(.5, .5);
            if (bar.RenderTransform is not ScaleTransform scale)
                bar.RenderTransform = scale = new ScaleTransform(1, h / 54);
            if (job != null && SystemParameters.ClientAreaAnimation)
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new System.Windows.Media.Animation.DoubleAnimation(h / 54, TimeSpan.FromMilliseconds(100)));
            else
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleY = h / 54;
            }
        }
    }
    void RefreshHistory()
    {
        var old = loading;
        loading = true;
        var q = Filter.Text.Trim();
        FilterHint.Visibility = ShowIf(Filter.Text.Length == 0);
        var list = FilterLibrary(sessions).Where(s => LibraryBrowser.Matches(s,q)).ToList();
        History.ItemsSource = list;
        History.SelectedItem = current;
        EmptyHistory.Visibility = ShowIf(list.Count == 0);
        EmptyHistory.Text = q.Length == 0 && !LibraryFiltered ? "No saved sessions" : "No matching sessions.";
        loading = old;
    }
    void FilterChanged(object sender, TextChangedEventArgs e)
    {
        if (!loading)
            RefreshHistory();
    }
    void SelectedSession(object sender, SelectionChangedEventArgs e)
    {
        if (loading || Busy || History.SelectedItem is not Session s || current == s)
            return;
        if (Save())
            LoadSession(s);
        else
            RefreshHistory();
    }
    void NewClick(object sender, RoutedEventArgs e)
    {
        if (!Busy && Save())
        {
            LoadSession(new());
            TitleBox.Focus();
        }
    }
    internal void LoadSession(Session s)
    {
        loading = true;
        debounce.Stop();
        dirty = false;
        StopPhrase();
        Timeline.IsSelectionRangeEnabled = false;
        Lines.SelectedItem = null;
        PhrasePlay.IsEnabled = false;
        player.Close();
        playing = false;
        Play.Content = "Play";
        Timeline.Value = 0;
        PositionText.Text = "00:00:00";
        current = s;
        LoadLanguages(s);

        TitleBox.Text = Saved ? s.Title : "";
        NameHint.Visibility = ShowIf(!Saved);
        Find.Clear();
        starred = false;
        Timer.Text = Session.Clock(s.Duration);
        Headline.Text = Saved ? s.Created.ToString("dddd, dd MMMM yyyy").Trim() : "";
        Status.Text = Saved ? "Saved on this PC  ·  " + s.Detail : Engine.Ready ? "" : "Reinstall Scribe to restore local transcription.";
        bool replay = Saved && File.Exists(s.AudioPath);
        Playback.Visibility = ShowIf(replay);
        if (replay)
        {
            Timeline.Maximum = Math.Max(1, s.Duration);
            // Open the device only when playback is requested.
        }
        loading = false;
        RefreshHistory();
        RefreshControls();
        RefreshLines();
        PaintWave();
        EditorLoadedSession();
        StudioSessionChanged();
        if (IsLoaded)
            Fade(Lines);
    }
    void RefreshControls()
    {
        ArcadePlayback();
        HealthNotice.Visibility=Visibility.Collapsed;
        if(job==null || job.Paused || job.Stopped)MiniLevel=0;
        Watermark.Visibility = ShowIf(viewPrefs.ShowAngel && Saved && !Busy);
        LiveAngelBox.Visibility = ShowIf(viewPrefs.ShowAngel && job != null);
        if (job == null) LiveAngel.SetAudio(0);
        New.IsEnabled = Import.IsEnabled = History.IsEnabled = Filter.IsEnabled = !Busy;
        if (job == null || !importing)
            FileProgress.Visibility = Visibility.Collapsed;
        Controls.Visibility = ShowIf(!Saved);
        Controls.IsEnabled = !Busy;
        SessionInfo.Visibility = ShowIf(Saved);
        SessionInfo.Text = current.Source + "    ·    " + SpeechName(current.Language);
        SessionInfo.ToolTip = SessionInfo.Text;
        KeepAudio.Visibility = ShowIf(!Saved);
        Delete.IsEnabled = Saved && !Busy;
        Notes.IsEnabled = Saved;
        Delete.Visibility = ShowIf(Saved && !Busy);
        Export.Visibility = Notes.Visibility = ShowIf(Saved);
        Pause.Visibility = ShowIf(job != null);
        Pause.IsEnabled = job != null && !job.Stopped;
        Pause.Content = job?.Paused == true ? "Resume" : "Pause";
        Record.Content = setup != null ? "Cancel" : job != null ? (job.Stopped ? "Cancel pending" : "■   Stop & save") : Saved ? "＋   New session" : Engine.Ready ? "●  Record" : "Check installation";
        Wave.Margin = new Thickness(0);
        Record.Background = Busy ? Brushes.Firebrick : (Brush)Resources["Pale"];
        Record.Foreground = Busy ? Brushes.White : (Brush)Resources["PaleText"];
        State.Text = setup != null ? "Preparing…" : Saved ? (current.Complete ? "Saved" : "Partial session") : "Ready";
        Import.IsEnabled = !Busy && Engine.Ready;
        if (!Saved && !Busy && !Engine.Ready)
            State.Text = "Setup needed";
        Follow.Visibility = ShowIf(job != null);
        ResumeImport.Visibility = ShowIf(!Busy && ImportSource.CanResume(current));
        TitleBox.IsReadOnly = setup != null;
    }
    internal string DraftTitle(string? file) =>
        !Saved && !string.IsNullOrWhiteSpace(TitleBox.Text) ? TitleBox.Text.Trim() :
        file == null ? current.Title : Path.GetFileNameWithoutExtension(file);

    void TitleChanged(object sender, TextChangedEventArgs e)
    {
        NameHint.Visibility = ShowIf(!Saved && TitleBox.Text.Length == 0);
        if (loading || !Saved)
            return;
        current.Title = TitleBox.Text.Trim();
        if (current.Title.Length == 0)
            current.Title = "Untitled session";
        if (Saved)
        {
            dirty = true;
            debounce.Stop();
            debounce.Start();
        }
    }
    bool Save()
    {
        if (!Saved || !dirty)
            return true;
        try
        {
            if (job != null)
                current.Duration = Math.Max(job.Elapsed, current.Lines.LastOrDefault()?.End ?? 0);
            Library.Save(current);
            dirty = false;
            lastError = null;
            Status.Text = "Saved locally  ·  " + DateTime.Now.ToString("HH:mm:ss");
            return true;
        }
        catch (Exception ex)
        {
            lastError = ex.Message;
            Status.Text = "Save failed. Export a copy before leaving. " + ex.Message;
            job?.Stop();
            return false;
        }
    }

    async Task<bool> Prepare()
    {
        if (Busy)
            return false;
        using var cts = setup = new CancellationTokenSource();
        RefreshControls();
        try
        {
            Status.Text = "Preparing offline transcription…";
            if (warmup != null)
                await warmup.WaitAsync(cts.Token);
            if (standby == null)
                await Engine.VerifyAsync("auto", cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            Status.Text = "Ready.";
            return true;
        }
        catch (OperationCanceledException) { Status.Text = "Cancelled."; }
        catch (Exception ex) { Warn(ex.Message); }
        finally
        {
            setup = null;
            RefreshControls();
            RefreshLines();
            if (closeWhenDone)
                _ = Dispatcher.InvokeAsync(Close);
        }
        return false;
    }
    async void RecordClick(object sender, RoutedEventArgs e)
    {
        if (setup != null)
        {
            setup.Cancel();
            return;
        }
        if (job != null)
        {
            if (job.Stopped)
            {
                if (Confirm("Discard unprocessed audio and keep the partial transcript?"))
                    job?.Abort();
            }
            else
                job.Stop();
            RefreshControls();
            return;
        }
        if (Saved)
        {
            NewClick(sender, e);
            return;
        }
        if (!Engine.Ready)
        {
            Warn("Reinstall Scribe to restore local transcription.");
            return;
        }

        await Start(null);
    }
    void PauseClick(object sender, RoutedEventArgs e)
    {
        if (job == null || job.Stopped)
            return;
        job.Paused = !job.Paused;
        RefreshControls();
    }
    async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (Busy)
            return;
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "Audio or video|*.wav;*.mp3;*.m4a;*.aac;*.flac;*.wma;*.mp4;*.mov;*.mkv;*.wmv|All files|*.*" };
        if (dialog.ShowDialog(this) == true)
            await ImportMany(dialog.FileNames);
    }
    void DragFiles(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;
        bool ready = !Busy && Engine.Ready && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
        e.Effects = ready ? DragDropEffects.Copy : DragDropEffects.None;
        EmptySurface.BorderThickness = new Thickness(ready ? 2 : 0);
        e.Handled = true;
    }
    void LeaveFiles(object sender, DragEventArgs e) => EmptySurface.BorderThickness = new Thickness(0);
    async void OnDrop(object sender, DragEventArgs e)
    {
        LeaveFiles(sender, e);
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;
        e.Handled = true;
        if (!Busy && e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            if (paths.Any(p => !File.Exists(p)))
            {
                Warn("Drop audio or video files only.");
                return;
            }
            await ImportMany(paths);
        }
    }
    async Task Start(string? file, Session? resume = null)
    {
        if (Busy || !Save())
            return;
        if (!Engine.Ready)
        {
            Warn("Reinstall Scribe to restore local transcription.");
            return;
        }
        if (Saved && file != null && resume == null)
        {
            if (!Confirm("Import with the current settings?\n\n" + Spoken.Text + (TranslationOn.IsChecked == true ? " → " + Target.Text : "") +
                (KeepAudio.IsChecked == true ? "\nKeep audio for replay" : "\nTranscript only") +
                "\n\nChoose New session to change these settings."))
                return;
            LoadSession(new());
        }
        int mode = SourceBox.SelectedIndex;
        using var selectedApp = file == null && mode >= 3 ? PickApp() : null;
        if (file == null && mode >= 3 && selectedApp == null) return;
        if (!await Prepare() || closeWhenDone)
            return;
        bool mic = file == null && SourceBox.SelectedIndex == 1, audio = KeepAudio.IsChecked == true;
        importing = file != null;
        var s = new Session
        {
            Title = DraftTitle(file),
            Source = file == null ? SourceName(mode) + (selectedApp == null ? "" : " · " + selectedApp.ProcessName) : Path.GetFileName(file),
            Language = resume?.Language ?? SpokenCode,
            Translate = resume?.Translate ?? TranslationOn.IsChecked == true,
            TargetLanguage = resume?.TargetLanguage ?? TargetCode,
            Folder = Path.Combine(root, Guid.NewGuid().ToString("N"))
        };
        if (resume != null)
        {
            s.Title = resume.Title;
            s.Tags = resume.Tags;
            s.Collection = resume.Collection;
            s.Notes = resume.Notes;
            s.Favorite = resume.Favorite;
            s.Lines.AddRange(resume.Lines);
            s.Translations = new(resume.Translations);
            s.Duration = s.Lines.LastOrDefault()?.End ?? 0;
            audio = File.Exists(resume.AudioPath);
        }
        try
        {
            if (preferences.Encrypt) ProtectFolder(s.Folder);
            Library.Save(s);
            if (file != null)
                ImportSource.Store(s, file);
        }
        catch (Exception ex) { Warn("Could not create the session. Check storage and permissions.\n" + ex.Message); return; }
        sessions.Insert(0, s);
        Array.Clear(levels);
        Filter.Clear();
        Follow.IsChecked = true;
        using var runner = job = new Recording
        {
            Options = preferences,
            SplitTracks = file == null && mode is 2 or 4,
            ResumeMs = s.Duration,
            Preview = file == null ? text => Dispatcher.Invoke(() => ShowDraft(text)) : null
        };
        LoadSession(s);
        Status.Text = audio ? "Saving transcript and audio on this PC." : "Saving transcript only. Audio will not be kept.";
        string? error = null;
        try
        {
            using var live = standby ?? new Engine.Live(threads: preferences.Cpu);
            standby = null;
            live.Language = s.Language;
            runningEngine = live;
            await runner.Run(s, file, mic, audio, batch => Dispatcher.Invoke(() =>
            {
                draft = "";
                Draft.Text = "";
                Draft.Visibility = Visibility.Collapsed;
                current.Lines.AddRange(batch);
                try
                {
                    Library.Append(current, batch);
                    Status.Text = "Saved locally  ·  " + DateTime.Now.ToString("HH:mm:ss");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    dirty = true;
                    runner.Stop();
                    Status.Text = "Recording stopped. Cannot save to disk. " + ex.Message;
                    error = Status.Text;
                    RefreshControls();
                }
                RefreshLines(true);
                QueueTranslations();
            }), (emit, token) =>
            {
                if (file == null)
                    Audio.Record(mode, runner, selectedApp, emit, token, message => Dispatcher.BeginInvoke(new Action(() => Status.Text = message)));
                else
                    Audio.Decode(file, emit, token, ms => runner.MediaDuration = ms);
            }, live.RecognizeAsync);
            s.Complete = error == null && (file == null || !runner.Stopped);
        }
        catch (OperationCanceledException) { s.Complete = false; }
        catch (Exception ex) { error = ex.Message; }
        finally
        {
            s.Duration = Math.Max(runner.Elapsed, s.Lines.LastOrDefault()?.End ?? 0);
            runningEngine = null;
            draft = "";
            Draft.Text = "";
            Draft.Visibility = Visibility.Collapsed;
            if (s.Complete && batchCount > 1 && s.Translate && !closeWhenDone)
            {
                State.Text = "Finishing translation";
                await translationTask;
            }
            job = null;
            dirty = true;
            bool saved = Save();
            if (saved)
                LoadSession(s);
            else
            {
                RefreshControls();
                RefreshLines();
                error = "Could not save. Export a copy. " + lastError;
            }

            if (runner.Stopped || error != null)
                haltQueue = true;
            if (saved && s.Complete && file != null)
            {
                ImportSource.Forget(s);
                if (error == null)
                    Status.Text = s.Lines.Count == 0 ? "File processed. No speech detected." :
                    $"Transcription complete   ·   {Session.Clock(s.Duration)}   ·   Saved locally";
            }
            if (error != null)
                Warn(error);
            if (closeWhenDone)
                Close();
        }
    }
    void ClosingWindow(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Busy)
        {
            e.Cancel = true;
            if (closeWhenDone)
            {
                if (Confirm("Cancel pending work and close once the current task exits?"))
                    job?.Abort();
                return;
            }
            if (!Confirm("Stop and finish saving before closing?"))
                return;
            closeWhenDone = true;
            StopTranslation();
            setup?.Cancel();
            job?.Stop();
            RefreshControls();
            return;
        }
        if (!Save() && !Confirm("Unsaved changes will be lost. Close anyway?"))
        {
            e.Cancel = true;
            closeWhenDone = false;
            return;
        }
        timer.Stop();
        debounce.Stop();
        player.Close();
    }
}
