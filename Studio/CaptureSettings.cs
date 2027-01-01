using System.Windows;
using System.Windows.Controls;
namespace Scribe;

public partial class MainWindow
{
    static string SourceName(int mode) => mode switch
    {
        1 => "Microphone", 2 => "Meeting", 3 => "Application", 4 => "App + mic", _ => "Computer audio"
    };

    static void ProtectFolder(string path)
    {
        Directory.CreateDirectory(path);
        Library.CheckSessionFiles(path);
        File.Encrypt(path);
        if (!File.GetAttributes(path).HasFlag(FileAttributes.Encrypted))
            throw new IOException("Windows EFS encryption unavailable. Recording cancelled.");
    }

    Func<Preferences> CaptureSettings(StackPanel box)
    {
        CheckBox Toggle(string name, bool value)
        {
            var c = new CheckBox { Content = name, IsChecked = value, Margin = new Thickness(0,6,0,6) };
            box.Children.Add(c);
            return c;
        }
        ComboBox Device(string title, bool mic, string saved)
        {
            List<Audio.Endpoint> devices;
            try { devices = Audio.Devices(mic); }
            catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidCastException)
            {
                devices = [new("", "Follow Windows default")];
                box.Children.Add(new TextBlock { Text=$"{title} device list unavailable. Check Windows Sound settings, then reopen Settings.",
                    TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,6,0,0) });
            }
            if (saved.Length > 0 && devices.All(d => d.Id != saved))
                devices.Add(new(saved, "Unavailable device • reconnect or change"));
            var c = new ComboBox { ItemsSource = devices, DisplayMemberPath = "Name", SelectedValuePath = "Id", SelectedValue = saved };
            box.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0,10,0,4) });
            box.Children.Add(c);
            return c;
        }
        var input = Device("Microphone", true, preferences.Input);
        var output = Device("Computer audio", false, preferences.Output);
        var echo = Toggle("Reduce echo in mixed recordings", preferences.Echo);
        var tracks = Toggle("Save separate mic and playback WAVs with meeting replay",preferences.Tracks);
        var monitor = Toggle("Warn about silence and clipping",preferences.Monitor);
        box.Children.Add(new TextBlock { Text="Separate tracks require Save audio for replay and use about 230 MB extra per hour. Applies to Meeting and App + mic.",TextWrapping=TextWrapping.Wrap });
        var meetings = Toggle("Suggest meeting mode when a call app uses the mic", preferences.Meetings);
        var tray = Toggle("Minimize to tray • double-click to restore", preferences.Tray);
        var encrypt = Toggle("Use Windows EFS for new sessions", preferences.Encrypt);
        box.Children.Add(new TextBlock { Text = "Requires EFS support. Back up your EFS key. Existing sessions and exports are unchanged.", TextWrapping = TextWrapping.Wrap });
        var updates = Toggle("Check GitHub releases on startup (online)", preferences.Updates);
        var inbox = new TextBox { Text = preferences.Inbox, IsReadOnly = true };
        var browse = new Button { Content = "Watch a folder for new recordings…", Margin = new Thickness(0,8,0,4) };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog();
            if (dlg.ShowDialog(Window.GetWindow(box)) == true) inbox.Text = dlg.FolderName;
        };
        var clear = new Button { Content = "Stop watching" };
        clear.Click += (_, _) => inbox.Clear();
        box.Children.Add(browse);
        box.Children.Add(inbox);
        box.Children.Add(clear);
        return () => preferences with
        {
            Input = input.SelectedValue as string ?? preferences.Input, Output = output.SelectedValue as string ?? preferences.Output,
            Tracks = tracks.IsChecked == true, Monitor = monitor.IsChecked == true,
            Meetings = meetings.IsChecked == true, Echo = echo.IsChecked == true,
            Tray = tray.IsChecked == true, Encrypt = encrypt.IsChecked == true,
            Updates = updates.IsChecked == true, Inbox = inbox.Text
        };
    }

    Process? PickApp()
    {
        var apps = new List<(int Id, long Start, string Label)>();
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            try
            {
                if (p.Id != Environment.ProcessId && p.MainWindowHandle != 0)
                    apps.Add((p.Id, p.StartTime.Ticks, $"{p.ProcessName} ({p.Id})  {p.MainWindowTitle}"));
            }
            catch (Exception) { /* inaccessible or exited */ }
        }
        apps.Sort((a,b) => string.CompareOrdinal(a.Label,b.Label));
        var dlg = new Window { Owner=this, Width=540, Height=420, WindowStartupLocation=WindowStartupLocation.CenterOwner, Title="Record an application and its child processes" };
        var layout = new DockPanel { Margin=new Thickness(14) };
        var accept = new Button { Content="Use application", IsEnabled=false, IsDefault=true };
        var list = new ListBox { ItemsSource=apps.Select(a => a.Label).ToArray() };
        list.SelectionChanged += (_,_) => accept.IsEnabled = list.SelectedIndex >= 0;
        accept.Click += (_,_) => dlg.DialogResult=true;
        DockPanel.SetDock(accept,Dock.Bottom);
        layout.Children.Add(accept);
        var note = new TextBlock { Text="Browser capture can include other tabs. Closing the app stops capture.", TextWrapping=TextWrapping.Wrap };
        DockPanel.SetDock(note,Dock.Top);
        layout.Children.Add(note);
        layout.Children.Add(list);
        dlg.Content=layout;
        ThemeDialog(dlg);
        if (dlg.ShowDialog()!=true) return null;
        var choice=apps[list.SelectedIndex];
        var target=Process.GetProcessById(choice.Id);
        if (target.StartTime.Ticks==choice.Start) return target;
        target.Dispose();
        throw new IOException("Selected application has closed.");
    }
}
