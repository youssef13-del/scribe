using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Scribe;

public partial class MainWindow
{
    sealed class ViewPrefs
    {
        public string Theme { get; set; } = "Dark";
        public int Scene { get; set; } = 9;
        public int Fps { get; set; } = 30;
        public double Density { get; set; } = .65;
        public double Glow { get; set; } = .25;
        public double Scanlines { get; set; } = .16;
        public double ReadingSize { get; set; } = 17;
        public bool MonoReading { get; set; }
        public bool Sounds { get; set; }
        public double Volume { get; set; } = .25;
        public bool GlobalKeys
        {
            get; set;
        }
        public string[]? Palette { get; set; }
        public AngelMotion Motion { get; set; } = new();
        public string Artwork { get; set; } = "angel";
        public bool MiniOnMinimize { get; set; } = true;
        public bool ShowAngel { get; set; } = true;
        public bool Pin { get; set; } = true;
        public double Alpha { get; set; } = .9;
        public double Size { get; set; } = 25;
    }
    ViewPrefs viewPrefs = new();
    CaptionSurface? captions;
    bool compactMode;
    HwndSource? studioSource;
    readonly List<int> studioKeys = new();
    const string StyleKey = @"Software\Scribe\Arcade";
    static readonly string[] StudioColors = { "Paper", "Ink", "Muted", "Edge", "Hover", "Selection", "Link", "HighlightBrush", "StarBrush", "Accent" };

    void StudioInit()
    {
        // Keep appearance separate from the session store. Tests use a temporary store.
        if (root != Library.Root)
        {
            viewPrefs.Theme = "Dark";
            ApplyStudioTheme();
            return;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StyleKey);
            if (key?.GetValue("View") is string json)
                viewPrefs = JsonSerializer.Deserialize<ViewPrefs>(json) ?? new();
        }
        catch (Exception) { viewPrefs = new(); }
        if (viewPrefs.Theme is not ("Dark" or "Light" or "System"))
            viewPrefs.Theme = "Dark";
        viewPrefs.Fps = viewPrefs.Fps is 15 or 30 or 60 ? viewPrefs.Fps : 30;
        viewPrefs.Motion = (viewPrefs.Motion ?? new AngelMotion()) with { Fps = viewPrefs.Fps };
        Backdrop.Visibility = ShowIf(viewPrefs.ShowAngel);
        viewPrefs.Alpha = Math.Clamp(viewPrefs.Alpha, .15, 1);
        viewPrefs.Size = Math.Clamp(viewPrefs.Size, 16, 48);
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && viewPrefs.MiniOnMinimize && !compactMode && !closed)
                _ = Dispatcher.InvokeAsync(() => { if (!closed && IsVisible && WindowState == WindowState.Minimized && !compactMode) ShowCaptions(true); });
        };
        SourceInitialized += (_, _) =>
        {
            studioSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            studioSource?.AddHook(StudioMessage);
            ApplyStudioTheme();
            RegisterStudioKeys();
        };
        Closed += (_, _) =>
        {
            ReleaseStudioKeys();
            if (studioSource is { IsDisposed: false })
                studioSource.RemoveHook(StudioMessage);
            captions?.Close();
            SaveViewPrefs();
        };
        ApplyStudioTheme();
    }
    void SaveViewPrefs()
    {
        if (root != Library.Root)
            return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(StyleKey);
            key.SetValue("View", JsonSerializer.Serialize(viewPrefs));
        }
        catch (Exception) { Status.Text = "Couldn't save view preferences."; }
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    void ApplyStudioTheme()
    {
        bool dark = viewPrefs.Theme == "Dark";
        if (viewPrefs.Theme == "System")
        {
            try
            {
                dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is int n && n == 0;
            }
            catch (Exception) { dark = false; }
        }
        ApplyPalette(dark);
        Resources["AngelMotion"] = viewPrefs.Motion ?? new AngelMotion();
        ApplyArcade();
        Resources["SelectedArtwork"] = ArtCatalog.Normalize(viewPrefs.Artwork);
        if (!Busy)
        {
            Record.Background = (Brush)Resources["Pale"];
            Record.Foreground = (Brush)Resources["PaleText"];
        }
        if (studioSource != null)
        {
            int mode = dark ? 1 : 0;
            DwmSetWindowAttribute(studioSource.Handle, 20, ref mode, sizeof(int));
        }
    }
    internal void ThemeDialog(Window dialog)
    {
        dialog.Resources["AngelMotion"] = Resources["AngelMotion"];
        dialog.Resources["SelectedArtwork"] = Resources["SelectedArtwork"];
        foreach (var key in StudioColors)
            dialog.Resources[key] = Resources[key];
        dialog.Background = (Brush)Resources["Paper"];
        dialog.Foreground = (Brush)Resources["Ink"];
        foreach (var t in new[] { typeof(Button), typeof(CheckBox), typeof(TextBox), typeof(ComboBox), typeof(ComboBoxItem) })
            if (Resources[t] is Style style && !dialog.Resources.Contains(t))
                dialog.Resources[t] = style;
    }
    void StudioViewClick(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Width = 250 };
        var pop = new Popup
        {
            PlacementTarget = StudioView,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            VerticalOffset = 4,
            PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None,
            Child = new Border
            {
                Background = (Brush)Resources["Paper"],
                BorderBrush = (Brush)Resources["Edge"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(1),
                Padding = new Thickness(12),
                Child = panel
            }
        };
        void Command(string text, Action action)
        {
            var btn = new Button { Content = text, Style = (Style)Resources["Quiet"], Margin = new Thickness(0, 1, 0, 1), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left };
            btn.Click += (_, _) => { pop.IsOpen = false; action(); };
            panel.Children.Add(btn);
        }
        panel.Resources = Resources;
        Command("Mini recorder", () => ShowCaptions(true));
        var mini = new CheckBox { Content="Mini recorder on minimize", IsChecked=viewPrefs.MiniOnMinimize, Foreground=(Brush)Resources["Ink"], Margin=new Thickness(4,6,4,6) };
        mini.Click += (_,_)=>{viewPrefs.MiniOnMinimize=mini.IsChecked==true;SaveViewPrefs();};
        panel.Children.Add(mini);
        Command(Topmost ? "Unpin main window" : "Keep main window on top", () => Topmost = !Topmost);
        Command(shelfHidden ? "Show library" : "Hide library", () => ToggleShelf(ShelfButton, new RoutedEventArgs()));
        panel.Children.Add(new Separator { Margin = new Thickness(0, 6, 0, 6) });
        panel.Children.Add(new TextBlock { Text = "Appearance", Style = (Style)Resources["Label"], Margin = new Thickness(5, 0, 0, 4) });
        var themes = new ComboBox { ItemsSource = new[] { "System", "Light", "Dark" }, SelectedItem = viewPrefs.Theme };
        themes.SelectionChanged += (_, _) =>
        {
            if (themes.SelectedItem is string name)
            {
                pop.IsOpen = false;
                viewPrefs.Theme = name;
                ApplyStudioTheme();
                SaveViewPrefs();
            }
        };
        panel.Children.Add(themes);
        Command("Mini recorder",()=>ShowCaptions(true));
        Command("Arcade display...", DisplayOptions);
        Command("Customize colors...", () => ColorEditor().ShowDialog());
        Command("ASCII artwork gallery...", () => ArtworkGallery().ShowDialog());
        Command("Artwork animation...", () => AnimationEditor().ShowDialog());
        var art = new CheckBox { Content = "Show ASCII artwork", IsChecked = viewPrefs.ShowAngel, Foreground = (Brush)Resources["Ink"], Margin = new Thickness(4, 14, 4, 0) };
        art.Click += (_, _) =>
        {
            viewPrefs.ShowAngel = art.IsChecked == true;
            Backdrop.Visibility = ShowIf(viewPrefs.ShowAngel);
            Watermark.Visibility = ShowIf(viewPrefs.ShowAngel && Saved && !Busy);
            LiveAngelBox.Visibility = ShowIf(viewPrefs.ShowAngel && job != null);
            SaveViewPrefs();
        };
        panel.Children.Add(art);
        var global = new CheckBox { Content = "Global shortcuts", IsChecked = viewPrefs.GlobalKeys, Foreground = (Brush)Resources["Ink"], Margin = new Thickness(4, 16, 4, 6) };
        global.Click += (_, _) => { viewPrefs.GlobalKeys = global.IsChecked == true; RegisterStudioKeys(); global.IsChecked = viewPrefs.GlobalKeys; SaveViewPrefs(); };
        panel.Children.Add(global);
        panel.Children.Add(new TextBlock { Text = "Ctrl+Alt+Shift with R to record or stop,\nP to pause, C to toggle captions.", Foreground = (Brush)Resources["Muted"], FontSize = 12, Margin = new Thickness(4, 0, 0, 4) });
        panel.PreviewKeyDown += (_, a) => { if (a.Key == Key.Escape) { pop.IsOpen = false; StudioView.Focus(); } };
        pop.Closed += (_, _) => panel.Resources = new ResourceDictionary();
        pop.IsOpen = true;
        if (panel.Children[0] is Button first)
            first.Focus();
    }
    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    void ReleaseStudioKeys()
    {
        if (studioSource is { IsDisposed: false })
        foreach (int id in studioKeys)
            UnregisterHotKey(studioSource.Handle, id);
        studioKeys.Clear();
    }
    void RegisterStudioKeys()
    {
        ReleaseStudioKeys();
        if (!viewPrefs.GlobalKeys || studioSource == null)
            return;
        foreach (int id in new[] { 82, 80, 67 })
        {
            if (!RegisterHotKey(studioSource.Handle, id, 0x4007, (uint)id))
            {
                ReleaseStudioKeys();
                viewPrefs.GlobalKeys = false;
                Status.Text = "Shortcut already in use. Global shortcuts are off.";
                return;
            }
            studioKeys.Add(id);
        }
    }
    IntPtr StudioMessage(IntPtr hwnd, int message, IntPtr key, IntPtr data, ref bool handled)
    {
        if (message == 0x001A && viewPrefs.Theme == "System")
            _ = Dispatcher.InvokeAsync(ApplyStudioTheme);
        if (message != 0x0312 || !studioKeys.Contains((int)key))
            return IntPtr.Zero;
        handled = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (closed || !IsEnabled || OwnedWindows.Cast<Window>().Any(w => w.IsVisible))
                return;
            if (key.ToInt32() == 82)
                StudioRecord();
            else if (key.ToInt32() == 80)
                PauseClick(Pause, new RoutedEventArgs());
            else
                CaptionsClick(CaptionsToggle, new RoutedEventArgs());
        });
        return IntPtr.Zero;
    }
    void StudioRecord()
    {
        if (job?.Stopped == true || setup != null)
            return;
        if (!Busy && Saved)
        {
            NewClick(New, new RoutedEventArgs());
            if (Saved)
                return;
        }
        if (job == null && !Engine.Ready)
        {
            RestoreStudio();
            Warn("Reinstall Scribe to restore transcription.");
            return;
        }
        RecordClick(Record, new RoutedEventArgs());
    }
    void RestoreStudio()
    {
        compactMode = false;
        if (closed)
            return;
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }
    void CaptionsClick(object sender, RoutedEventArgs e)
    {
        if (captions != null)
            captions.Close();
        else
            ShowCaptions(false);
    }
    void ShowCaptions(bool compact)
    {
        if (captions == null)
        {
            var overlay = new CaptionSurface(this);
            captions = overlay;
            overlay.Closed += (_, _) =>
            {
                captions = null;
                if (compactMode)
                    RestoreStudio();
                CaptionsToggle.ToolTip = "Floating captions";
                SaveViewPrefs();
            };
            overlay.Show();
            CaptionsToggle.ToolTip = "Close captions";
        }
        captions?.Update();
        if (compact)
        {
            compactMode = true;
            captions?.SetCompact();
            Hide();
        }
    }
    void StudioTick() => captions?.Update();
    void StudioSessionChanged() => captions?.Update();
}
