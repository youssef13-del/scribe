using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Scribe;

public partial class LibraryBrowser : Window
{
    readonly List<Session> source;
    readonly DispatcherTimer delay = new() { Interval = TimeSpan.FromMilliseconds(200) };
    internal Button? Command { get; private set; }
    internal Session? Selected => Results.SelectedItem as Session;

    internal LibraryBrowser(MainWindow owner, List<Session> sessions, Session current, bool artwork)
    {
        InitializeComponent();
        if (owner.IsLoaded) Owner = owner;
        owner.ThemeDialog(this);
        Resources["AngelInk"] = Resources["Ink"];
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        source = sessions;
        Emblem.Visibility = artwork ? Visibility.Visible : Visibility.Collapsed;
        Kind.ItemsSource = new[] { "All sessions", "Favorites", "With audio", "Incomplete" };
        Folders.ItemsSource = new[] { "All folders" }.Concat(source.Select(s => s.Collection)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order()).ToArray();
        Order.ItemsSource = new[] { "Newest", "Oldest", "Title", "Longest" };
        Kind.SelectedIndex = Folders.SelectedIndex = Order.SelectedIndex = 0;
        Results.SelectionChanged += (_,_) => Inspect();
        Results.MouseDoubleClick += (_,e) =>
        {
            if (e.OriginalSource is DependencyObject element && ItemsControl.ContainerFromElement(Results,element) is ListBoxItem)
                Finish(OpenSession);
        };
        foreach (var button in new[] { OpenSession, Organize, Protect, Storage, Restore, More })
            button.Click += (_,_) => Finish(button);
        foreach (var filter in new[] { Kind, Folders, Order })
            filter.SelectionChanged += (_,_) => Refresh();
        Clear.Click += (_,_) => { Query.Clear(); Kind.SelectedIndex = Folders.SelectedIndex = 0; Refresh(); };
        Query.TextChanged += (_,_) =>
        {
            Hint.Visibility = Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            OpenSession.IsEnabled = Inspector.IsEnabled = Results.IsEnabled = false;
            delay.Stop();
            delay.Start();
        };
        delay.Tick += (_,_) => Refresh();
        Closed += (_,_) => delay.Stop();
        Loaded += (_,_) => Query.Focus();
        Refresh();
        if (Results.Items.Contains(current))
        {
            Results.SelectedItem = current;
            Results.ScrollIntoView(current);
        }
    }

    void Finish(Button command)
    {
        if (!command.IsEnabled || (delay.IsEnabled && command != Storage && command != Restore && command != More)) return;
        Command = command;
        DialogResult = true;
    }

    internal void Refresh()
    {
        delay.Stop();
        Results.IsEnabled = true;
        var previous = Selected;
        string query = Query.Text.Trim();
        var matches = source.Where(s =>
            (Folders.SelectedIndex <= 0 || string.Equals(s.Collection,Folders.SelectedItem as string,StringComparison.CurrentCultureIgnoreCase)) &&
            (Kind.SelectedIndex switch { 1 => s.Favorite, 2 => File.Exists(s.AudioPath), 3 => !s.Complete, _ => true }) &&
            Matches(s,query));
        var rows = (Order.SelectedIndex switch
        {
            1 => matches.OrderBy(s => s.Created),
            2 => matches.OrderBy(s => s.Title,StringComparer.CurrentCultureIgnoreCase),
            3 => matches.OrderByDescending(s => s.Duration),
            _ => matches.OrderByDescending(s => s.Created)
        }).ToList();
        Total.Text = $"{rows.Count:N0} of {source.Count:N0}";
        Results.ItemsSource = rows;
        Results.SelectedItem = previous != null && rows.Contains(previous) ? previous : rows.FirstOrDefault();
        NoResults.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Notice.Text = source.Count == 0 ? "No saved sessions yet" : "No matching sessions";
        Clear.Visibility = source.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Inspect();
    }

    internal static bool Matches(Session s, string query)
    {
        bool Has(string? value) => value?.Contains(query,StringComparison.CurrentCultureIgnoreCase) == true;
        return query.Length == 0 || Has(s.Title) || Has(s.Collection) || Has(s.Tags) || Has(s.Notes)
            || s.Lines.Any(l => Has(l.Annotation) || Has(l.Display));
    }

    void Inspect()
    {
        var s = Selected;
        OpenSession.IsEnabled = Inspector.IsEnabled = s != null && !delay.IsEnabled;
        Inspector.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        Emblem.Opacity = s == null ? .65 : .065;
        if (s == null) return;
        NameLabel.Text = s.Title;
        Details.Text = string.Join("   ·   ",new[] { s.Source, s.Collection, s.Tags, File.Exists(s.AudioPath) ? "Audio saved" : "Transcript only" }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        string q = Query.Text.Trim();
        var lines = s.Lines.Where(l => l.Display.Contains(q,StringComparison.CurrentCultureIgnoreCase) ||
            l.Annotation.Contains(q,StringComparison.CurrentCultureIgnoreCase)).Take(12).ToArray();
        Excerpt.Text = s.Lines.Count == 0 ? "No speech detected" :
            string.Join("\n\n", (lines.Length == 0 ? s.Lines.Take(12) : lines).Select(l => string.IsNullOrWhiteSpace(l.Annotation) ? l.Display : l.Display + "\n" + l.Annotation));
    }
}

public partial class MainWindow
{
    void ManageLibrary(object sender, RoutedEventArgs e)
    {
        if (Busy) { Status.Text = "Finish recording or importing to manage sessions."; return; }
        if (!Save()) return;
        try
        {
            var browser = new LibraryBrowser(this,sessions,current,viewPrefs.ShowAngel);
            if (browser.ShowDialog() != true || Busy) return;
            var command = browser.Command;
            if (command == browser.Storage) LibraryStorage();
            else if (command == browser.Restore) ProtectedCopy(true);
            else if (command == browser.More) LibraryToolsClick(sender,e);
            else if (browser.Selected is Session selected && Save())
            {
                ResetLibrary();
                LoadSession(selected);
                if (command == browser.Organize) LibraryMetadata(false);
                else if (command == browser.Protect) ProtectedCopy(false);
            }
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
}
