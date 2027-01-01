using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
namespace Scribe;

record Preferences(string Terms = "", bool Focus = false, int Threads = 0, bool Quick = false, string Input = "", string Output = "", bool Meetings = false, bool Tray = false, string Inbox = "", bool Encrypt = false, bool Updates = false, bool Echo = true, bool Tracks = false, bool Monitor = true)
{
    public static int Automatic => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
    public int Cpu => Threads <= 0 ? Automatic : Math.Clamp(Threads, 1, Math.Min(16, Environment.ProcessorCount));
    public static string Location => Path.Combine(Path.GetDirectoryName(Library.Root)!, "recognition.json");
    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Location));
            if (p?.Terms is { Length: <= 8000 } && p.Input != null && p.Output != null && p.Inbox != null)
            {
                _ = new Lexicon(p.Terms);
                return p;
            }
        }
        catch (Exception) { }
        return new();
    }
}

sealed class Lexicon
{
    readonly Dictionary<string, string> spellings = new(StringComparer.OrdinalIgnoreCase);
    readonly Regex? words;
    readonly List<string> terms = new();
    public Lexicon(string settings)
    {
        foreach (var line in settings.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = line.Split("=>", 2, StringSplitOptions.TrimEntries);
            if (pair.Any(s => s.Length is 0 or > 64 || s.Contains("<|")) || terms.Count >= 80)
                throw new ArgumentException("Use up to 80 entries, with 1 to 64 characters per term.");
            var term = pair[^1];
            terms.Add(term);
            spellings[pair[0]] = term;
            spellings[term] = term;
        }
        if (terms.Count > 0)
            words = new Regex(@"(?<![\p{L}\p{M}\p{N}])(?:" + string.Join("|", spellings.Keys.OrderByDescending(x => x.Length).Select(Regex.Escape)) + @")(?![\p{L}\p{M}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
    }
    public string Correct(string text) => words?.Replace(text, m => spellings[m.Value]) ?? text;
    public string Hints(SpeechContext context)
    {
        if (terms.Count == 0)
            return context.Hints ?? "";
        var result = "";
        foreach (var term in terms.OrderByDescending(t => (context.Prior ?? "").Contains(t, StringComparison.OrdinalIgnoreCase))
            .Take(10).Append(context.Hints ?? "").Where(t => t.Length != 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var next = result.Length == 0 ? term : result + ", " + term;
            if (Encoding.UTF8.GetByteCount(next) <= 256)
                result = next;
        }
        return result;
    }
}

// Suppress steady background components with a rolling spectral floor.
// Restrict attenuation to protect sustained speech. Replay is never filtered.
sealed class VoiceFocus
{
    const int N = 512;
    readonly double[] floor = new double[N / 2 + 1];
    static readonly double[] window = Enumerable.Range(0, N).Select(i => Math.Sin(Math.PI * (i + .5) / N)).ToArray();
    static readonly System.Numerics.Complex[] roots = Enumerable.Range(0, N / 2).Select(i => System.Numerics.Complex.FromPolarCoordinates(1, -2 * Math.PI * i / N)).ToArray();
    static void Transform(System.Numerics.Complex[] a, bool inverse)
    {
        for (int i = 1, j = 0; i < N; i++)
        {
            int bit = N >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }
            j ^= bit;
            if (i < j)
                (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= N; len *= 2)
            for (int i = 0; i < N; i += len)
                for (int k = 0; k < len / 2; k++)
                {
                    var w = roots[k * N / len];
                    var x = a[i + k];
                    var y = a[i + k + len / 2] * (inverse ? System.Numerics.Complex.Conjugate(w) : w);
                    a[i + k] = x + y;
                    a[i + k + len / 2] = x - y;
                }
    }
    public void Apply(short[] samples)
    {
        var sum = new double[samples.Length];
        var a = new System.Numerics.Complex[N];
        for (int pos = -N / 2; pos < samples.Length; pos += N / 2)
        {
            for (int i = 0; i < N; i++)
                a[i] = (uint)(pos + i) < samples.Length ? samples[pos + i] * window[i] : 0;
            Transform(a, false);
            for (int k = 0; k <= N / 2; k++)
            {
                double magnitude = a[k].Magnitude;
                floor[k] += (magnitude - floor[k]) * (magnitude < floor[k] ? .35 : .018);
                double gain = Math.Clamp(1 - .8 * floor[k] / (magnitude + 1), .38, 1);
                if (k < 4 || k > 170)
                    gain *= .65;
                a[k] *= gain;
                if (k > 0 && k < N / 2)
                    a[N - k] *= gain;
            }
            Transform(a, true);
            for (int i = 0; i < N; i++)
            if ((uint)(pos + i) < samples.Length)
                sum[pos + i] += a[i].Real * window[i] / N;
        }
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (short)Math.Clamp(sum[i], short.MinValue, short.MaxValue);
    }
}

public partial class MainWindow
{
    Preferences preferences = Preferences.Load();
    void SettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new Window { Owner = this, Title = "Settings", Width = 570, Height = 640, MinWidth = 380, MinHeight = 420, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var box = new StackPanel { Margin = new Thickness(22) };
        var shell = new DockPanel();
        var tabs = new WrapPanel { Margin = new Thickness(16,14,16,0) };
        var footer = new StackPanel { Margin = new Thickness(22,4,22,15) };
        var pages = new Grid();
        DockPanel.SetDock(tabs,Dock.Top);
        DockPanel.SetDock(footer,Dock.Bottom);
        shell.Children.Add(tabs); shell.Children.Add(footer); shell.Children.Add(pages);
        window.Content = shell;
        void Page(string title, StackPanel body)
        {
            var page = new ScrollViewer { Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
            var tab = new Button { Content=title, Padding=new Thickness(12,7,12,7), Margin=new Thickness(0,0,5,4) };
            void Select()
            {
                foreach(ScrollViewer item in pages.Children) item.Visibility=ShowIf(item==page);
                foreach(Button b in tabs.Children)
                {
                    b.SetResourceReference(BackgroundProperty,b==tab?"Ink":"Paper");
                    b.SetResourceReference(ForegroundProperty,b==tab?"Paper":"Ink");
                }
            }
            tabs.Children.Add(tab); pages.Children.Add(page); tab.Click+=(_,_)=>Select();
            if(pages.Children.Count==1) Select(); else page.Visibility=Visibility.Collapsed;
        }
        Page("Speech",box);
        TextBlock Label(string text, double size = 14)
        {
            var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Margin = new Thickness(0, 4, 0, 7) };
            box.Children.Add(label);
            return label;
        }
        Label("Vocabulary", 20).FontWeight = FontWeights.SemiBold;
        Label("Use one term per line. To correct a phrase, enter heard => preferred.", 13);
        var terms = new TextBox { Text = preferences.Terms, AcceptsReturn = true, Height = 135, MaxLength = 8000, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(7) };
        box.Children.Add(terms);
        Label("Recognition", 18).FontWeight = FontWeights.SemiBold;
        Label("Volume, pace and noise reduction adjust automatically.", 13);
        var quick = new CheckBox { Content = "Shorter live phrases", IsChecked = preferences.Quick };
        box.Children.Add(quick);
        Label("Short phrases appear sooner but can split words.", 12);
        Label("CPU threads");
        var cpu = new ComboBox { ItemsSource = new[] { "Automatic (" + Preferences.Automatic + ")" }.Concat(Enumerable.Range(1, Math.Min(Environment.ProcessorCount, 16)).Select(x => x.ToString())).ToArray(), SelectedIndex = Math.Clamp(preferences.Threads, 0, Math.Min(Environment.ProcessorCount, 16)) };
        box.Children.Add(cpu);
        box = new StackPanel { Margin = new Thickness(22), IsEnabled=!Busy };
        Page("Recording",box);
        var captureSettings = CaptureSettings(box);
        box = new StackPanel { Margin = new Thickness(22), IsEnabled=!Busy };
        Page("Models",box);
        ModelPanel(box,window);
        box = new StackPanel { Margin = new Thickness(22) };
        Page("Appearance",box);
        foreach(var pair in new (string Name, Action Open)[] {
            ("Colors",()=>ColorEditor().ShowDialog()), ("Artwork",()=>ArtworkGallery().ShowDialog()),
            ("Motion",()=>AnimationEditor().ShowDialog()), ("Display and sound",DisplayOptions) })
        {
            var link=new Button { Content=pair.Name, Margin=new Thickness(0,0,0,8) };
            link.Click+=(_,_)=>pair.Open(); box.Children.Add(link);
        }
        box = new StackPanel { Margin = new Thickness(22) };
        Page("System",box);
        Label("Scribe 1.1",20).FontWeight=FontWeights.SemiBold;
        Label("Build 1.1.4   ·   Windows x64",13);
        var releases=new Button {Content="View releases on GitHub",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,18)};
        releases.Click+=(_,_)=>{
            try {Process.Start(new ProcessStartInfo("https://github.com/youssef13-del/scribe/releases/latest"){ UseShellExecute=true });}
            catch(Exception e){MessageBox.Show(window,e.Message,"Scribe");}
        };
        box.Children.Add(releases);
        var info = Label("", 13);
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(panel);
        var save = new Button { Content = "Save settings", Padding = new Thickness(12, 7, 12, 7), IsEnabled = !Busy };
        var report = new Button { Content = "Save diagnostics", Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(12, 7, 12, 7) };
        save.SetResourceReference(BackgroundProperty, "Accent");
        save.Foreground = System.Windows.Media.Brushes.White;
        save.IsDefault = true;
        panel.Children.Add(save);
        panel.Children.Add(report);
        terms.IsReadOnly = Busy;
        cpu.IsEnabled = quick.IsEnabled = !Busy;
        if (Busy)
            Label("Finish the current session before changing settings.", 12);
        using var app = Process.GetCurrentProcess();
        TimeSpan last = TimeSpan.Zero;
        var clock = Stopwatch.StartNew();
        void Sample()
        {
            app.Refresh();
            var total = app.TotalProcessorTime;
            long mem = app.WorkingSet64;
            if (runningEngine?.Usage() is { } usage)
            {
                total += usage.Cpu;
                mem += usage.Bytes;
            }
            double utilization = Math.Clamp((total - last).TotalMilliseconds / (Math.Max(1, clock.ElapsedMilliseconds) * Environment.ProcessorCount) * 100, 0, 100);
            string value = last == TimeSpan.Zero ? "Measuring" : utilization.ToString("0.0") + "% CPU";
            last = total;
            clock.Restart();
            info.Text = $"{value}    {mem / 1048576:N0} MB    {Environment.ProcessorCount} logical processors\n" + Compatibility();
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Sample();
        window.Closed += (_, _) => timer.Stop();
        save.Click += (_, _) =>
        {
            try
            {
                _ = new Lexicon(terms.Text);
                var next = captureSettings() with { Terms = terms.Text, Threads = cpu.SelectedIndex, Quick = quick.IsChecked == true };
                Directory.CreateDirectory(Path.GetDirectoryName(Preferences.Location)!);
                Library.Write(Preferences.Location, JsonSerializer.Serialize(next));
                preferences = next;
                ConfigureBackground();
                standby?.Dispose();
                standby = null;
                window.Close();
            }
            catch (Exception ex) { MessageBox.Show(window, ex.Message, "Settings"); }
        };
        report.Click += (_, _) =>
        {
            var dlg = new SaveFileDialog { FileName = "Scribe-diagnostics.txt", Filter = "Text|*.txt" };
            if (dlg.ShowDialog(window) == true)
                try
                {
                    Library.Write(dlg.FileName, $"Scribe 1.1 (build 1.1.4)   {DateTimeOffset.Now:u}\n{Environment.OSVersion}   {RuntimeInformation.ProcessArchitecture}\n{info.Text}\nThreads {preferences.Cpu}\nAudio processing automatic\nPending {job?.Pending ?? 0}\nDelay ms {Math.Max(0, (job?.Elapsed ?? 0) - (job?.Processed ?? 0))}\n");
                }
                catch (Exception ex) { MessageBox.Show(window, ex.Message, "Diagnostics"); }
        };
        ThemeDialog(window);
        Sample();
        timer.Start();
        window.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; window.Close(); } };
        window.ShowDialog();
    }
    Engine.Live? runningEngine;
    static string Compatibility() => !Engine.Ready ? "Offline files missing" : "CPU mode   \u00b7   Offline files present";
}
