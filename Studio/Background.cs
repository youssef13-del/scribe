using System.Windows;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using Forms = System.Windows.Forms;
namespace Scribe;

public partial class MainWindow
{
    readonly DispatcherTimer monitor = new() { Interval = TimeSpan.FromSeconds(4) };
    Forms.NotifyIcon? trayIcon;
    bool monitoring, polling, prompted;
    string? candidateCall;
    string watched = "";
    readonly Dictionary<string,(long Length,long Time)> observed = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> handled = new(StringComparer.OrdinalIgnoreCase);
    void ConfigureBackground()
    {
        if (!monitoring)
        {
            monitoring = true;
            monitor.Tick += Poll;
            StateChanged += (_,_) =>
            {
                if (trayIcon != null && WindowState == WindowState.Minimized) Hide();
            };
            Closed += (_,_) => { monitor.Stop(); trayIcon?.Dispose(); };
        }
        if (preferences.Tray && trayIcon == null)
        {
            trayIcon = new Forms.NotifyIcon { Icon=System.Drawing.SystemIcons.Application, Visible=true, Text="Scribe • double-click to restore" };
            trayIcon.DoubleClick += (_,_) => RestoreStudio();
        }
        if (!preferences.Tray) { trayIcon?.Dispose(); trayIcon=null; }
        candidateCall=null;
        prompted=false;
        if (watched != preferences.Inbox)
        {
            watched=preferences.Inbox;
            observed.Clear();
            handled.Clear();
            if (Directory.Exists(watched))
                foreach (var path in Directory.EnumerateFiles(watched)) handled.Add(path);
        }
        monitor.IsEnabled = preferences.Meetings || watched.Length > 0 || preferences.Tray;
        if (preferences.Updates && !checkedRelease) { checkedRelease=true; _ = CheckRelease(); }
    }


    static string? ActiveCall()
    {
        using var devices = new MMDeviceEnumerator();
        foreach (var d in devices.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active))
        using (d)
        {
            var sessions = d.AudioSessionManager.Sessions;
            for (int i=0;i<sessions.Count;i++)
            {
                using var session=sessions[i];
                if ((int)session.State != 1 || session.GetProcessID == 0) continue;
                try
                {
                    using var p=Process.GetProcessById((int)session.GetProcessID);
                    string name=p.ProcessName.ToLowerInvariant();
                    if (name is "zoom" or "ms-teams" or "teams" or "slack" or "discord" or "webex") return name;
                    if (name is "chrome" or "msedge" or "firefox")
                        foreach (var window in Process.GetProcessesByName(name))
                        using (window)
                            if (Regex.IsMatch(window.MainWindowTitle, @"Meet - |Google Meet|Microsoft Teams|Zoom Meeting",RegexOptions.IgnoreCase)) return name;
                }
                catch (ArgumentException) { }
            }
        }
        return null;
    }

    bool IdleForAutomation => !closed && !Busy && !closeWhenDone && batchCount==0 && !playing &&
        !dirty && IsEnabled && !OwnedWindows.Cast<Window>().Any(w => w.IsVisible);
    async void Poll(object? sender,EventArgs args)
    {
        if (trayIcon != null) trayIcon.Text = job == null ? "Scribe" : importing ? "Scribe • importing" : "Scribe • recording";
        if (polling || !IdleForAutomation || (!Saved && !string.IsNullOrWhiteSpace(TitleBox.Text))) return;
        polling=true;
        try
        {
            if (preferences.Meetings)
            {
                string? call = null;
                try { call = await Task.Run(ActiveCall); }
                catch(Exception e) when(e is COMException or UnauthorizedAccessException or InvalidCastException)
                {
                    if(!closed) Status.Text="Meeting detection paused. Check Windows audio devices.";
                }
                if (!IdleForAutomation || !preferences.Meetings || (!Saved && !string.IsNullOrWhiteSpace(TitleBox.Text))) return;
                if (call != candidateCall) { candidateCall=call; prompted=false; }
                else if (call != null && !prompted)
                {
                    prompted=true;
                    RestoreStudio();
                    if (Confirm($"{call} may be in a call. Start recording your microphone and all selected output audio with everyone's permission?") && Save())
                    {
                        if (Saved) LoadSession(new());
                        SourceBox.SelectedIndex=2;
                        await Start(null);
                    }
                    return;
                }
            }
            if (watched.Length==0 || !Directory.Exists(watched) || (!Saved && TitleBox.Text.Trim().Length>0)) return;
            foreach (var path in Directory.EnumerateFiles(watched))
            {
                if (handled.Contains(path) || !Regex.IsMatch(path,@"\.(wav|mp3|mp4|m4a|aac|wma|wmv|flac)$",RegexOptions.IgnoreCase)) continue;
                var f=new FileInfo(path);
                if (f.Attributes.HasFlag(FileAttributes.ReparsePoint) || f.Length==0) continue;
                var stamp=(f.Length,f.LastWriteTimeUtc.Ticks);
                if (!observed.TryGetValue(path,out var previous) || previous!=stamp) { observed[path]=stamp; continue; }
                try { using var test=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None); }
                catch (IOException) { continue; }
                if (!Save()) return;
                handled.Add(path);
                observed.Remove(path);
                LoadSession(new());
                await Start(path);
                break;
            }
        }
        catch (Exception ex) { if (!closed) Status.Text=ex.Message; }
        finally { polling=false; }
    }

    bool checkedRelease;
    async Task CheckRelease()
    {
        try
        {
            using var client = new System.Net.Http.HttpClient { Timeout=TimeSpan.FromSeconds(12), MaxResponseContentBufferSize=1024*1024 };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Scribe/1.0");
            using var json=JsonDocument.Parse(await client.GetStringAsync("https://api.github.com/repos/youssef13-del/scribe/releases/latest"));
            var tag=json.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v','V');
            if (!Version.TryParse(tag,out var v) || v<=typeof(MainWindow).Assembly.GetName().Version ||
                !preferences.Updates || !IdleForAutomation) return;
            var asset=json.RootElement.GetProperty("assets").EnumerateArray().FirstOrDefault(a=>
                a.GetProperty("name").GetString()==$"Scribe-{v}-Offline-Setup.exe");
            if (asset.ValueKind!=JsonValueKind.Object || !asset.TryGetProperty("digest",out var digest) ||
                digest.GetString() is not string hash || !Regex.IsMatch(hash,@"^sha256:[a-fA-F0-9]{64}$")) return;
            bool signed=typeof(MainWindow).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute),false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>().Any(a=>a.Key=="ReleaseSigned" && a.Value=="true");
            if(!signed)
            {
                if(Confirm($"Build {v} is available. This installation is unsigned. Open the GitHub release to update manually?"))
                    Process.Start(new ProcessStartInfo("https://github.com/youssef13-del/scribe/releases/latest"){UseShellExecute=true});
                return;
            }
            if (!Confirm($"Download the Scribe {v} installer and verify its publisher?")) return;
            var link=asset.GetProperty("browser_download_url").GetString();
            if (link==null || !link.StartsWith("https://github.com/youssef13-del/scribe/releases/download/",StringComparison.Ordinal)) return;
            await DownloadUpdate(link,hash[7..]);
        }
        catch (Exception ex) { if (!closed) Status.Text="Update check failed. "+ex.Message; }
    }

    async Task DownloadUpdate(string link,string hash)
    {
        var dir=Directory.CreateTempSubdirectory("ScribeUpdate-");
        var path=Path.Combine(dir.FullName,"ScribeSetup.exe");
        bool keep=false;
        try
        {
            using var http=new System.Net.Http.HttpClient { Timeout=TimeSpan.FromMinutes(30) };
            using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(30));
            await using(var input=await http.GetStreamAsync(link,limit.Token))
            await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,81920,true))
            {
                await input.CopyToAsync(output,limit.Token);
                output.Position=0;
                var calculated=await System.Security.Cryptography.SHA256.HashDataAsync(output,limit.Token);
                if (!hash.Equals(Convert.ToHexString(calculated),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Installer checksum mismatch.");
            }
            var verify=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"))
            {
                CreateNoWindow=true, UseShellExecute=false,
                ArgumentList={ "-NoProfile","-NonInteractive","-Command",
                    "$a=Get-AuthenticodeSignature -LiteralPath $env:SCRIBE_APP; $b=Get-AuthenticodeSignature -LiteralPath $env:SCRIBE_SETUP; if($a.Status -ne 'Valid' -or $b.Status -ne 'Valid' -or $a.SignerCertificate.Thumbprint -ne $b.SignerCertificate.Thumbprint){exit 1};exit 0" }
            };
            verify.Environment["SCRIBE_APP"]=Environment.ProcessPath;
            verify.Environment["SCRIBE_SETUP"]=path;
            using var check=Process.Start(verify) ?? throw new IOException("Could not verify signatures.");
            await check.WaitForExitAsync(limit.Token);
            if (check.ExitCode!=0) throw new IOException("Update requires matching signed releases.");
            if (IdleForAutomation && preferences.Updates && Confirm("Installer verified. Close Scribe and open setup?"))
            {
                if(!IdleForAutomation || !Save())return;
                Process.Start(new ProcessStartInfo(path){UseShellExecute=false});
                keep=true;
                Close();
            }
        }
        finally { if (!keep) File.Delete(path); }
    }
}
