using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace Scribe;

public partial class MainWindow
{
    string libraryCollection = "", libraryTag = "";
    bool favoritesOnly;
    bool LibraryFiltered => libraryCollection.Length != 0 || libraryTag.Length != 0 || favoritesOnly;

    static string[] SessionTags(string? tags) => (tags ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        .Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
    IEnumerable<Session> FilterLibrary(IEnumerable<Session> source) =>
        source.Where(s => (!favoritesOnly || s.Favorite) &&
            (libraryCollection.Length == 0 || String.Equals(s.Collection, libraryCollection, StringComparison.CurrentCultureIgnoreCase)) &&
            (libraryTag.Length == 0 || SessionTags(s.Tags).Contains(libraryTag, StringComparer.CurrentCultureIgnoreCase)));

    void LibraryToolsClick(object sender, RoutedEventArgs e)
    {
        if (Busy)
        {
            Status.Text = "Finish the recording or import to manage the library.";
            return;
        }
        var menu = new ContextMenu { PlacementTarget = sender as UIElement, Placement = PlacementMode.Bottom };
        void Item(string title, Action action, bool enabled = true, bool selected = false)
        {
            var item = new MenuItem { Header = title, IsEnabled = enabled, IsChecked = selected };
            item.Click += (_, _) =>
            {
                try
                {
                    if (!Busy)
                        action();
                }
                catch (Exception ex) { Warn(ex.Message); }
            };
            menu.Items.Add(item);
        }
        Item("All sessions", ResetLibrary, true, !LibraryFiltered && Filter.Text.Length == 0);
        Item("Favorites only", () => { favoritesOnly = !favoritesOnly; RefreshHistory(); }, true, favoritesOnly);
        Item("Filter by folder or tag…", () => LibraryMetadata(true), sessions.Count > 0, libraryCollection != "" || libraryTag != "");
        menu.Items.Add(new Separator());
        Item(current.Favorite ? "Remove from favorites" : "Add to favorites", () =>
        {
            current.Favorite = !current.Favorite;
            dirty = true;
            Save();
            RefreshHistory();
        }, Saved);
        Item("Organize session…", () => LibraryMetadata(false), Saved);
        Item("Storage…", LibraryStorage);
        menu.Items.Add(new Separator());
        Item("Save password-protected copy…", () => ProtectedCopy(false), Saved);
        Item("Restore protected copy…", () => ProtectedCopy(true));
        menu.IsOpen = true;
    }

    void ResetLibrary()
    {
        favoritesOnly = false;
        libraryCollection = libraryTag = "";
        Filter.Clear();
        RefreshHistory();
    }

    Window LibraryPanel(string title, out StackPanel content, double width = 440)
    {
        content = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = width,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Content = content,
            FontSize = 14,
            FontFamily = FontFamily
        };
        content.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        return dialog;
    }
    static void LibraryLabel(StackPanel panel, string text) => panel.Children.Add(
        new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6) });
    static (Button Accept, Button Cancel) LibraryButtons(StackPanel panel, string title)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        var accept = new Button { Content = title, IsDefault = true, Padding = cancel.Padding };
        buttons.Children.Add(cancel);
        buttons.Children.Add(accept);
        panel.Children.Add(buttons);
        return (accept, cancel);
    }
    void LibraryMetadata(bool filter)
    {
        var dialog = LibraryPanel(filter ? "Filter library" : "Organize session", out var body);
        var folders = sessions.Select(s => s.Collection).Where(s => !String.IsNullOrWhiteSpace(s)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order().ToArray();
        var tags = sessions.SelectMany(s => SessionTags(s.Tags)).Distinct(StringComparer.CurrentCultureIgnoreCase).Order().ToArray();
        LibraryLabel(body, filter ? "Folder · leave empty for all" : "Folder · choose or create");
        var folder = new ComboBox { ItemsSource = folders, IsEditable = true, Text = filter ? libraryCollection : current.Collection ?? "", MinHeight = 34 };
        body.Children.Add(folder);
        LibraryLabel(body, filter ? "Tag · leave empty for all" : "Tags · separate with commas");
        var tag = new ComboBox { ItemsSource = tags, IsEditable = true, Text = filter ? libraryTag : current.Tags ?? "", MinHeight = 34 };
        body.Children.Add(tag);
        var favorite = new CheckBox { Content = filter ? "Favorites only" : "Favorite", IsChecked = filter ? favoritesOnly : current.Favorite, Margin = new Thickness(0, 14, 0, 0) };
        body.Children.Add(favorite);
        var (ok, _) = LibraryButtons(body, filter ? "Apply" : "Save");
        ok.Click += (_, _) => dialog.DialogResult = true;
        ThemeDialog(dialog);
        if (dialog.ShowDialog() != true || Busy)
            return;
        if (filter)
        {
            libraryCollection = folder.Text.Trim();
            libraryTag = tag.Text.Trim();
            favoritesOnly = favorite.IsChecked == true;
            Status.Text = LibraryFiltered ? "Library filtered. Choose All sessions to reset." : "Showing all sessions.";
        }
        else
        {
            current.Collection = folder.Text.Trim();
            current.Tags = String.Join(", ", SessionTags(tag.Text));
            current.Favorite = favorite.IsChecked == true;
            dirty = true;
            Save();
        }
        RefreshHistory();
    }

    static string StorageSize(long bytes) => bytes >= 1073741824 ? $"{bytes / 1073741824d:N2} GB" : bytes >= 1048576 ? $"{bytes / 1048576d:N1} MB" : $"{bytes / 1024d:N1} KB";

    void LibraryStorage()
    {
        if (!Save())
            return;
        var dialog = LibraryPanel("Recording storage", out var body, 590);
        var list = new ListBox { Height = 240, Margin = new Thickness(0, 6, 0, 2), DisplayMemberPath = "Label" };
        var total = new TextBlock { Text = "Checking local storage…", TextWrapping = TextWrapping.Wrap };
        body.Children.Add(total);
        body.Children.Add(list);
        LibraryLabel(body, "Removing replay audio keeps the transcript and notes. External media and exported files are unchanged.");
        var (remove, close) = LibraryButtons(body, "Remove replay audio");
        remove.IsEnabled = false;
        remove.IsDefault = false;
        close.Content = "Close";
        CancellationTokenSource? scan = null;
        async void Scan()
        {
            var source = scan = new CancellationTokenSource();
            remove.IsEnabled = false;
            var entries = sessions.ToArray();
            try
            {
                var data = await Task.Run(() => entries.Select(s =>
                {
                    source.Token.ThrowIfCancellationRequested();
                    long used = 0, audio = 0;
                    foreach (var name in Library.OwnedFiles)
                    {
                        var info = new FileInfo(Path.Combine(s.Folder, name));
                        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            continue;
                        used += info.Length;
                        if (name.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))
                            audio += info.Length;
                    }
                    return new
                    {
                        Session = s,
                        Used = used,
                        Audio = audio,
                        Label = $"{StorageSize(used)}    {s.Title}"
                    };
                }).OrderByDescending(x => x.Used).ToList());
                if (source.IsCancellationRequested)
                    return;
                total.Text = $"{entries.Length} sessions    {StorageSize(data.Sum(x => x.Used))} total    {StorageSize(data.Sum(x => x.Audio))} replay audio";
                list.ItemsSource = data;
                list.SelectedValuePath = "Session";
                list.SelectedValue = current;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { total.Text = ex.Message; }
            finally
            {
                scan = null;
                source.Dispose();
                remove.IsEnabled = list.SelectedValue is Session s && File.Exists(s.AudioPath);
            }
        }
        list.SelectionChanged += (_, _) => remove.IsEnabled = scan == null && list.SelectedValue is Session s && File.Exists(s.AudioPath);
        remove.Click += (_, _) =>
        {
            if (scan != null || list.SelectedValue is not Session s || Busy || !sessions.Contains(s) ||
               MessageBox.Show(dialog, $"Permanently remove all replay and separate audio tracks for “{s.Title}”?", "Remove replay audio", MessageBoxButton.YesNo,
                   MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;
            try
            {
                if (Path.GetDirectoryName(s.Folder) != root || !Guid.TryParseExact(Path.GetFileName(s.Folder), "N", out _) ||
                   File.GetAttributes(s.Folder).HasFlag(FileAttributes.ReparsePoint) || File.GetAttributes(s.AudioPath).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("Invalid session path.");
                if (s == current)
                    player.Close();
                Library.CheckSessionFiles(s.Folder);
                File.Delete(Path.Combine(s.Folder,"microphone.wav"));
                File.Delete(Path.Combine(s.Folder,"playback.wav"));
                File.Delete(s.AudioPath);
                if (s == current)
                    LoadSession(s);
                Scan();
            }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Scribe"); }
        };
        dialog.Loaded += (_, _) => Scan();
        dialog.Closed += (_, _) => scan?.Cancel();
        ThemeDialog(dialog);
        dialog.ShowDialog();
    }

    void ProtectedCopy(bool restore)
    {
        if (!Save())
            return;
        const string files = "Scribe protected copy (*.scribe)|*.scribe";
        FileDialog picker = restore ? new OpenFileDialog { Filter = files, CheckFileExists = true }
            : new SaveFileDialog { Filter = files, DefaultExt = ".scribe", FileName = "Scribe-" + current.Created.ToString("yyyyMMdd-HHmm"), OverwritePrompt = true };
        if (picker.ShowDialog(this) != true)
            return;
        if (!restore && !picker.FileName.EndsWith(".scribe", StringComparison.OrdinalIgnoreCase))
        {
            Warn("Choose a .scribe file.");
            return;
        }
        var target = current;
        var dialog = LibraryPanel(restore ? "Restore protected copy" : "Protect a copy", out var body);
        LibraryLabel(body, restore ? "A new unencrypted session will be saved in your local library. The archive stays protected." :
            "Your transcript, notes and saved audio will be encrypted in a separate file. The original remains unencrypted until you delete it.");
        LibraryLabel(body, restore ? "Password" : "Password · at least 12 characters");
        var password = new PasswordBox { Padding = new Thickness(7), MaxLength = 256 };
        body.Children.Add(password);
        var repeat = new PasswordBox { Padding = new Thickness(7), MaxLength = 256 };
        if (!restore)
        {
            LibraryLabel(body, "Confirm password");
            body.Children.Add(repeat);
            LibraryLabel(body, "Keep the password safe. Scribe cannot recover it.");
        }
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        body.Children.Add(message);
        var (go, _) = LibraryButtons(body, restore ? "Restore" : "Encrypt copy");
        CancellationTokenSource? work = null;
        dialog.Closing += (_, args) => { if (work != null) { args.Cancel = true; work.Cancel(); message.Text = "Cancelling…"; } };
        dialog.Loaded += (_, _) => password.Focus();
        go.Click += async (_, _) =>
        {
            if (work != null)
                return;
            string key = password.Password;
            if (String.IsNullOrWhiteSpace(key) || (!restore && key.Length < 12))
            {
                message.Text = "Enter a valid password.";
                return;
            }
            if (!restore && key != repeat.Password)
            {
                message.Text = "Passwords do not match.";
                return;
            }
            var path = picker.FileName;
            var source = work = new CancellationTokenSource();
            go.IsEnabled = password.IsEnabled = repeat.IsEnabled = false;
            message.Text = restore ? "Restoring…" : "Encrypting…";
            bool success = false;
            try
            {
                if (restore)
                {
                    var restored = await Task.Run(() => LibraryArchive.Read(root, path, key, source.Token));
                    sessions.Insert(0, restored);
                    ResetLibrary();
                    LoadSession(restored);
                    Status.Text = "Restored an unencrypted local copy.";
                }
                else
                {
                    await Task.Run(() => LibraryArchive.Write(target, path, key, source.Token));
                    Status.Text = "Protected copy saved. The original remains in your library.";
                }
                success = true;
            }
            catch (OperationCanceledException) { message.Text = "Cancelled."; }
            catch (CryptographicException) { message.Text = restore ? "Wrong password or damaged archive." : "Could not encrypt this copy."; }
            catch (Exception ex) { message.Text = ex.Message; }
            finally
            {
                password.Clear();
                repeat.Clear();
                go.IsEnabled = password.IsEnabled = repeat.IsEnabled = true;
                work = null;
                source.Dispose();
            }
            if (success)
                dialog.Close();
        };
        ThemeDialog(dialog);
        dialog.ShowDialog();
    }
}
