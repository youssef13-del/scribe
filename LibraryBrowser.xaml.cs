using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Scribe;

public partial class LibraryBrowser : Window
{
    readonly MainWindow studio;
    readonly List<Session> source;
    List<Session> displayed;
    bool inTrash, working, refreshing;
    bool Selecting => Results.SelectionMode == SelectionMode.Multiple;
    readonly DispatcherTimer delay = new() { Interval = TimeSpan.FromMilliseconds(200) };
    internal Button? Command { get; private set; }
    internal Session? Selected => Results.SelectedItem as Session;

    internal LibraryBrowser(MainWindow owner, List<Session> sessions, Session current, bool artwork)
    {
        InitializeComponent();
        if (owner.IsLoaded) Owner = owner;
        owner.ThemeDialog(this);
        Resources["AngelInk"] = owner.Resources["AngelInk"];
        Width = Math.Min(Width,SystemParameters.WorkArea.Width);
        Height = Math.Min(Height,SystemParameters.WorkArea.Height);
        studio = owner;
        displayed = source = sessions;
        Closing += (_, e) => { if (working) e.Cancel = true; };
        Purge.Click += async (_, _) => await ProcessSelection(true);
        TrashView.Click += async (_, _) => await SwitchView();
        Transfer.Click += async (_, _) => await ProcessSelection();
        SelectMode.Click += (_, _) => SetSelectionMode(!Selecting);
        SelectAllShown.Click += (_, _) =>
        {
            if (Results.SelectedItems.Count == Results.Items.Count) Results.UnselectAll();
            else Results.SelectAll();
        };
        Results.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (!Selecting) SetSelectionMode(true);
                Results.SelectAll();
            }
            else if (e.Key == Key.Delete && !e.IsRepeat)
            {
                e.Handled = true;
                await ProcessSelection(inTrash);
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Query.Focus();
                Query.SelectAll();
            }
            else if (e.Key == Key.Escape && Selecting)
            {
                e.Handled = true;
                SetSelectionMode(false);
            }
        };
        Emblem.Visibility = artwork ? Visibility.Visible : Visibility.Collapsed;
        Kind.ItemsSource = new[] { "All sessions", "Favorites", "With audio", "Incomplete" };
        ReloadFolders();
        Order.ItemsSource = new[] { "Newest", "Oldest", "Title", "Longest" };
        Kind.SelectedIndex = Folders.SelectedIndex = Order.SelectedIndex = 0;
        Results.SelectionChanged += (_,_) => Inspect();
        Results.MouseDoubleClick += (_,e) =>
        {
            if (!Selecting && !inTrash && e.OriginalSource is DependencyObject element && ItemsControl.ContainerFromElement(Results,element) is ListBoxItem)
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
            Purge.IsEnabled = Transfer.IsEnabled = SelectAllShown.IsEnabled = SelectMode.IsEnabled = false;
            OpenSession.IsEnabled = Inspector.IsEnabled = Results.IsEnabled = false;
            ActionStatus.Text = "";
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
        if (working || !command.IsEnabled || (delay.IsEnabled && command != Storage && command != Restore && command != More)) return;
        Command = command;
        DialogResult = true;
    }

    internal void Refresh()
    {
        if (refreshing) return;
        delay.Stop();
        Results.IsEnabled = true;
        var previous = Selected;
        string query = Query.Text.Trim();
        var matches = displayed.Where(s =>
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
        Total.Text = $"{rows.Count:N0} of {displayed.Count:N0}";
        refreshing = true;
        Results.UnselectAll();
        Results.ItemsSource = rows;
        if (Selecting || inTrash)
            Results.UnselectAll();
        else
            Results.SelectedItem = previous != null && rows.Contains(previous) ? previous : rows.FirstOrDefault();
        refreshing = false;
        NoResults.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Notice.Text = displayed.Count > 0 ? "No matching sessions" : inTrash ? "Trash is empty" : "No saved sessions yet";
        Clear.Visibility = displayed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Inspect();
    }

    void ReloadFolders()
    {
        Folders.ItemsSource = new[] { "All folders" }.Concat(displayed.Select(s => s.Collection)
            .Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order()).ToArray();
        Folders.SelectedIndex = 0;
    }

    void SetSelectionMode(bool enabled)
    {
        var previous = Selected;
        refreshing = true;
        Results.UnselectAll();
        Results.SelectionMode = enabled ? SelectionMode.Multiple : SelectionMode.Extended;
        if (!enabled && !inTrash && Results.Items.Count > 0)
            Results.SelectedItem = previous ?? Results.Items[0];
        refreshing = false;
        ActionStatus.Text = enabled ? "Choose sessions" : "";
        Inspect();
        Results.Focus();
    }

    internal void ShowSessions(List<Session>? trash)
    {
        refreshing = true;
        try
        {
            Results.UnselectAll();
            displayed = trash ?? source;
            inTrash = trash != null;
            Heading.Text = inTrash ? "Trash" : "Library";
            TrashView.ToolTip = inTrash ? "Return to saved sessions" : "Restore or permanently delete sessions";
            TrashView.Content = inTrash ? "Back to library" : "Trash";
            Storage.Visibility = Restore.Visibility = inTrash ? Visibility.Collapsed : Visibility.Visible;

            Query.Clear();
            Kind.SelectedIndex = 0;
            ReloadFolders();
            Results.SelectionMode = SelectionMode.Extended;
            ActionStatus.Text = inTrash && displayed.Count > 0 ? "Select a session to restore or delete" : "";
        }
        finally { refreshing = false; }
        Refresh();
    }

    async Task SwitchView()
    {
        if (working) return;
        working = true;
        Body.IsEnabled = false;
        delay.Stop();
        try
        {
            ShowSessions(inTrash ? null : await Task.Run(() => LibraryTrash.Read(studio.SessionPath)));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Cannot open Trash"); }
        finally
        {
            refreshing = working = false;
            Body.IsEnabled = true;
        }
    }

    async Task ProcessSelection(bool permanent = false)
    {
        if (permanent && !inTrash) return;
        if (working || delay.IsEnabled || Results.SelectedItems.Count == 0) return;
        var selected = Results.SelectedItems.Cast<Session>().ToArray();
        if (permanent)
        {
            string names = string.Join("\n", selected.Take(4).Select(s => s.Title));
            if (selected.Length > 4) names += $"\n+ {selected.Length - 4:N0} more";
            string count = selected.Length == 1 ? "1 session" : $"{selected.Length:N0} sessions";
            if (MessageBox.Show(this, $"Permanently delete {count}?\n\n{names}\n\nThis removes transcripts, notes and saved audio. You cannot undo this.",
                "Delete forever", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        }
        if (!inTrash && !ConfirmMove(this, selected)) return;
        working = true;
        Body.IsEnabled = false;
        ActionStatus.Text = permanent ? "Deleting..." : inTrash ? "Restoring…" : "Moving…";
        try
        {
            var result = permanent ? await Task.Run(() => LibraryTrash.Purge(studio.SessionPath, selected))
                : await studio.TransferLibrary(selected, inTrash);
            if (inTrash)
            {
                var restored = result.Moved.ToHashSet();
                displayed.RemoveAll(restored.Contains);
            }
            refreshing = true;
            try
            {
                var folder = Folders.SelectedItem;
                ReloadFolders();
                if (Folders.Items.Contains(folder)) Folders.SelectedItem = folder;
            }
            finally { refreshing = false; }
            string action = permanent ? "Deleted forever" : inTrash ? "Restored" : "Moved to Trash";
            ActionStatus.Text = $"{action} · {result.Moved.Count:N0}";
            if (result.Errors.Count != 0)
                MessageBox.Show(this, $"{result.Errors.Count:N0} sessions could not be processed.\n\n" +
                    string.Join("\n", result.Errors.Take(3)), "Library", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            ActionStatus.Text = "Could not complete action";
            MessageBox.Show(this, ex.Message, "Library");
        }
        finally
        {
            working = false;
            Body.IsEnabled = true;
            Refresh();
        }
    }

    internal static bool ConfirmMove(Window owner, Session[] selected)
    {
        string names = string.Join("\n", selected.Take(3).Select(s => s.Title));
        if (selected.Length > 3) names += $"\n+ {selected.Length - 3:N0} more";
        string count = selected.Length == 1 ? "1 session" : $"{selected.Length:N0} sessions";
        return MessageBox.Show(owner, $"Move {count} to Trash?\n\n{names}\n\nTranscripts, notes and saved audio stay on this PC. Restore them from Library → Trash.",
            "Move to Trash", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    internal static bool Matches(Session s, string query)
    {
        bool Has(string? value) => value?.Contains(query,StringComparison.CurrentCultureIgnoreCase) == true;
        return query.Length == 0 || Has(s.Title) || Has(s.Collection) || Has(s.Tags) || Has(s.Notes)
            || s.Lines.Any(l => Has(l.Annotation) || Has(l.Display))
            || s.Translations.Any(p => p.Key >= 0 && p.Key < s.Lines.Count && p.Value?.Source == s.Lines[p.Key].Text && Has(p.Value.Text));
    }

    void Inspect()
    {
        if (refreshing) return;
        var s = Selected;
        int count = Results.SelectedItems.Count;
        bool bulk = Selecting || count > 1;
        bool canAct = count > 0 && !delay.IsEnabled;
        OpenSession.IsEnabled = canAct && !bulk && !inTrash;
        Inspector.IsEnabled = canAct;
        OpenSession.Visibility = bulk || inTrash ? Visibility.Collapsed : Visibility.Visible;
        PreviewActions.Visibility = OpenSession.Visibility;
        Transfer.Visibility = Visibility.Visible;
        Purge.Visibility = inTrash ? Visibility.Visible : Visibility.Collapsed;
        Purge.IsEnabled = inTrash && canAct;
        Purge.Content = count > 1 ? $"Delete forever ({count:N0})" : "Delete forever";
        Transfer.IsEnabled = canAct;
        Transfer.Content = (inTrash ? "Restore" : "Move to Trash") + (count > 1 ? $" ({count:N0})" : "");
        SelectMode.Content = Selecting ? "Done" : "Select";
        SelectMode.IsEnabled = !delay.IsEnabled && (Selecting || Results.Items.Count > 0);
        SelectAllShown.Visibility = bulk ? Visibility.Visible : Visibility.Collapsed;
        SelectAllShown.IsEnabled = !delay.IsEnabled && Results.Items.Count > 0;
        SelectAllShown.Content = count > 0 && count == Results.Items.Count ? "Clear selection" : "Select all shown";
        More.Visibility = bulk || inTrash ? Visibility.Collapsed : Visibility.Visible;
        Inspector.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible;
        Emblem.Opacity = s == null ? .65 : .065;
        if (s == null) return;
        if (count > 1)
        {
            NameLabel.Text = $"{count:N0} sessions selected";
            Details.Text = inTrash ? "Restore to Library or delete forever" : "You can restore these sessions from Trash.";
            Excerpt.Text = string.Join("\n", Results.SelectedItems.Cast<Session>().Take(16).Select(item => item.Title));
            if (count > 16) Excerpt.Text += $"\n+ {count-16:N0} more";
            return;
        }
        NameLabel.Text = s.Title;
        Details.Text = string.Join("   ·   ",new[] { s.Source, s.Collection, s.Tags, File.Exists(s.AudioPath) ? "Audio saved" : "Transcript only" }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        string q = Query.Text.Trim();
        string Display(Line l, int i)
        {
            var translated = s.Translations.GetValueOrDefault(i);
            return string.Join("\n",new[] { l.Display, translated?.Source == l.Text ? translated.Text : "", l.Annotation }
                .Where(t => !string.IsNullOrWhiteSpace(t)).Distinct());
        }
        var excerpts = s.Lines.Select(Display);
        var matches = excerpts.Where(t => t.Contains(q,StringComparison.CurrentCultureIgnoreCase)).Take(12).ToArray();
        Excerpt.Text = s.Lines.Count == 0 ? "No speech detected" : string.Join("\n\n",matches.Length == 0 ? excerpts.Take(12) : matches);
    }
}

public partial class MainWindow
{
    internal string SessionPath => root;

    internal async Task<LibraryTrash.Result> TransferLibrary(Session[] selected, bool restore)
    {
        if (Busy || !Save()) throw new IOException("Finish recording and save your changes first.");
        var previous = current;
        bool closeCurrent = !restore && selected.Contains(previous);
        if (closeCurrent) LoadSession(new());
        try
        {
            var result = await Task.Run(() => LibraryTrash.Transfer(root, selected, restore));
            LibraryTrash.Apply(root, sessions, result, restore);
            RefreshHistory();
            return result;
        }
        finally
        {
            if (closeCurrent && sessions.Contains(previous)) LoadSession(previous);
        }
    }

    void DeleteToTrash()
    {
        if (Busy || !Saved || !Save() || !LibraryBrowser.ConfirmMove(this, [current])) return;
        var previous = current;
        LoadSession(new());
        try
        {
            var result = LibraryTrash.Transfer(root, [previous], false);
            LibraryTrash.Apply(root, sessions, result, false);
            if (result.Errors.Count > 0) throw new IOException(result.Errors[0]);
            RefreshHistory();
            Status.Text = "Moved to Trash. Open Manage library to restore.";
        }
        catch (Exception ex)
        {
            if (sessions.Contains(previous)) LoadSession(previous);
            Warn(ex.Message);
        }
    }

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
