using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.IO.MemoryMappedFiles;
using System.Security.Cryptography;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyVersion("1.1.5.0")]
[assembly: AssemblyFileVersion("1.1.5.0")]
[assembly: AssemblyInformationalVersion("1.1")]
[assembly: AssemblyProduct("Scribe")]
[assembly: AssemblyCompany("Scribe")]
[assembly: AssemblyTitle("Scribe 1.1 Setup")]

static class Setup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScribeRecorder_6356EE49";
    const string Marker = ".scribe-6356ee49";
    const string AppMutex = @"Local\ScribeRecorder_6356EE49";
    const string SetupMutex = @"Local\ScribeSetup_6356EE49";
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Scribe");
    static readonly string Target = Path.Combine(Root, "Scribe.exe");
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Scribe - Transcription.lnk");

    static string Child(string dir, string name)
    {
        var full = Path.GetFullPath(Path.Combine(dir, name));
        if (!full.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) ||
            Path.IsPathRooted(name) || name.Contains(":") || name.Contains("..\\"))
            throw new InvalidDataException("Invalid package entry.");
        return full;
    }
    // Hold the same named object for the entire filesystem change. A one-time
    // check alone lets Scribe launch between the check and the directory swap.
    static Mutex Reserve(string name, string message)
    {
        bool first;
        var guard = new Mutex(false, name, out first);
        if (first) return guard;
        guard.Dispose();
        throw new IOException(message);
    }
    static void CheckOwner(string dir)
    {
        var marker = Path.Combine(dir, Marker);
        if (!Directory.Exists(dir) || !File.Exists(marker) ||
            (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0 ||
            new FileInfo(marker).Length > 128 ||
            !File.ReadAllText(marker).StartsWith("Scribe ",StringComparison.Ordinal))
            throw new IOException("Setup cannot change this folder. It is not a Scribe installation.");
    }
    static void RemoveFiles(string dir)
    {
        CheckOwner(dir);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("files")))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var file = Child(dir, line);
                var parent = Path.GetDirectoryName(file);
                while (!parent.Equals(dir,StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(parent) && (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("An installation subfolder is a link. Removal stopped.");
                    folders.Add(parent);
                    parent = Path.GetDirectoryName(parent);
                }
                files.Add(file);
            }
        }
        // Validate the entire list before deleting any files. Never recurse
        // into folders the user added to their installation.
        foreach (var file in files)
            if (File.Exists(file)) File.Delete(file);
        File.Delete(Path.Combine(dir, "Uninstall.exe"));
        File.Delete(Path.Combine(dir, Marker));
        var ordered = new List<string>(folders);
        ordered.Sort((a,b) => b.Length.CompareTo(a.Length));
        ordered.Add(dir);
        foreach (var folder in ordered)
            if (Directory.Exists(folder) && Directory.GetFileSystemEntries(folder).Length == 0)
                Directory.Delete(folder);
    }
#if UNINSTALL
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                if (MessageBox.Show("Remove Scribe? Your saved sessions will stay on this PC.",
                    "Uninstall Scribe", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 0;
                CheckOwner(Root);
                using (Reserve(AppMutex, "Please close Scribe and try again.")) { }
                var helper = Path.Combine(Path.GetTempPath(), "ScribeRemove-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(Application.ExecutablePath, helper);
                Process.Start(helper, Process.GetCurrentProcess().Id.ToString());
                return 0;
            }
            if (args.Length != 1 || !Path.GetFileName(Application.ExecutablePath).StartsWith("ScribeRemove-")) return 1;
            try {
                using (var parent = Process.GetProcessById(int.Parse(args[0])))
                    if (!parent.WaitForExit(10000)) throw new IOException("Uninstaller is busy.");
            } catch (ArgumentException) {}
            using (Reserve(SetupMutex, "Scribe Setup is running. Try again when it finishes."))
            using (Reserve(AppMutex, "Please close Scribe and try again."))
            {
                RemoveFiles(Root);
                File.Delete(Shortcut);
                Registry.CurrentUser.DeleteSubKeyTree(Key, false);
            }
            MessageBox.Show("Scribe has been removed.", "Scribe");
            return 0;
        }
        catch (Exception e) { MessageBox.Show(e.Message, "Scribe removal"); return 1; }
    }
#else
    static Stream OpenPayload(Assembly assembly)
    {
        long offset, length;
        string expected;
        using (var info = new StreamReader(assembly.GetManifestResourceStream("payload")))
        {
            offset = long.Parse(info.ReadLine());
            length = long.Parse(info.ReadLine());
            expected = info.ReadLine();
        }
        if (length <= 0 || offset < 0 || new FileInfo(assembly.Location).Length - offset < length)
            throw new InvalidDataException("The installer is incomplete. Get a fresh copy of Scribe Setup.");
        using (var mapped = MemoryMappedFile.CreateFromFile(assembly.Location, FileMode.Open, null, 0, MemoryMappedFileAccess.Read))
        {
            var data = mapped.CreateViewStream(offset, length, MemoryMappedFileAccess.Read);
            try
            {
                using (var sha = SHA256.Create())
                    if (Convert.ToBase64String(sha.ComputeHash(data)) != expected)
                        throw new InvalidDataException("The installer is damaged. Get a fresh copy of Scribe Setup.");
                data.Position = 0;
                return data;
            }
            catch { data.Dispose(); throw; }
        }
    }

    static void Extract(string dir)
    {
        if (Directory.Exists(dir)) throw new IOException("The setup staging directory already exists.");
        Directory.CreateDirectory(dir);
        var assembly = Assembly.GetExecutingAssembly();
        using (var data = OpenPayload(assembly))
        using (var zip = new ZipArchive(data, ZipArchiveMode.Read))
        {
            long required = 32L * 1024 * 1024;
            foreach (var item in zip.Entries) required = checked(required + item.Length);
            var drive = new DriveInfo(Path.GetPathRoot(dir));
            if (drive.AvailableFreeSpace < required)
                throw new IOException("Setup needs " + Math.Ceiling(required / 1048576.0) + " MB free on " + drive.Name);
            foreach (var item in zip.Entries)
            {
                var name = item.FullName.Replace('/', '\\');
                if (!name.StartsWith("Scribe\\", StringComparison.Ordinal)) throw new InvalidDataException("Unexpected package path.");
                if (name.EndsWith("\\")) continue;
                var path = Child(dir, name.Substring(7));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var from = item.Open())
                using (var to = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    from.CopyTo(to);
            }
        }
        using (var source = assembly.GetManifestResourceStream("remove"))
        using (var output = File.Create(Path.Combine(dir, "Uninstall.exe"))) source.CopyTo(output);
        if (!File.Exists(Path.Combine(dir, "Scribe.exe")) || !File.Exists(Path.Combine(dir, "Scribe.dll")))
            throw new InvalidDataException("The application package is incomplete.");
        File.WriteAllText(Path.Combine(dir, Marker), "Scribe 1");
    }
    static void Register()
    {
        // Restore an existing Start menu entry and uninstall metadata if
        // registration fails after an otherwise successful directory swap.
        byte[] oldShortcut = File.Exists(Shortcut) ? File.ReadAllBytes(Shortcut) : null;
        var oldValues = new Dictionary<string, object>();
        var oldKinds = new Dictionary<string, RegistryValueKind>();
        bool hadKey;
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
        {
            hadKey = key != null;
            if (hadKey)
                foreach (var name in key.GetValueNames())
                {
                    oldValues[name] = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    oldKinds[name] = key.GetValueKind(name);
                }
        }
        try { WriteRegistration(); }
        catch
        {
            try
            {
                if (oldShortcut != null) File.WriteAllBytes(Shortcut, oldShortcut);
                else if (File.Exists(Shortcut)) File.Delete(Shortcut);
            }
            finally
            {
                if (!hadKey) Registry.CurrentUser.DeleteSubKey(Key, false);
                else using (var key = Registry.CurrentUser.CreateSubKey(Key))
                {
                    foreach (var name in oldValues.Keys)
                        key.SetValue(name, oldValues[name], oldKinds[name]);
                    foreach (var name in new[] { "DisplayName", "DisplayVersion", "DisplayIcon",
                        "InstallLocation", "UninstallString", "NoModify", "NoRepair" })
                        if (!oldValues.ContainsKey(name)) key.DeleteValue(name, false);
                }
            }
            throw;
        }
    }
    static void WriteRegistration()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Shortcut));
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        dynamic link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Target;
        link.Description = "Scribe local transcription";
        link.WorkingDirectory = Root;
        link.IconLocation = Target + ",0";
        link.Save();
        using (var key = Registry.CurrentUser.CreateSubKey(Key))
        {
            key.SetValue("DisplayName","Scribe");
            key.SetValue("DisplayVersion","1.1.5");
            key.SetValue("DisplayIcon",Target);
            key.SetValue("InstallLocation",Root);
            key.SetValue("UninstallString","\"" + Path.Combine(Root,"Uninstall.exe") + "\"");
            key.SetValue("NoModify",1);
            key.SetValue("NoRepair",1);
        }
    }
    static void Install()
    {
        using (Reserve(AppMutex, "Please close Scribe and try again.")) { }
        var stage = Root + ".new-" + Guid.NewGuid().ToString("N");
        var prior = Root + ".old-" + Guid.NewGuid().ToString("N");
        if (Directory.Exists(Root)) CheckOwner(Root);
        try
        {
            Extract(stage);
            using (Reserve(AppMutex, "Please close Scribe and try again."))
            {
                if (Directory.Exists(Root))
                {
                    CheckOwner(Root);
                    Directory.Move(Root, prior);
                }
                bool moved = false;
                try
                {
                    Directory.Move(stage,Root);
                    moved = true;
                    Register();
                }
                catch
                {
                    if (moved) Directory.Move(Root,stage);
                    if (Directory.Exists(prior)) Directory.Move(prior,Root);
                    throw;
                }
            }
            // A locked file in the obsolete installation cannot invalidate
            // the new installation. Keep any unknown files in the old folder.
            if (Directory.Exists(prior))
            {
                try { RemoveFiles(prior); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        finally
        {
            if (Directory.Exists(stage) && (File.GetAttributes(stage) & FileAttributes.ReparsePoint)==0)
                Directory.Delete(stage,true);
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length==2 && args[0]=="--test-extract")
        {
            try { Extract(Path.GetFullPath(args[1])); return 0; }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        if (args.Length == 1 && args[0] == "--update")
        {
            try
            {
                using (Reserve(SetupMutex, "Setup is already running."))
                {
                    CheckOwner(Root);
                    if (FileVersionInfo.GetVersionInfo(Target).FileMajorPart != 1 ||
                        FileVersionInfo.GetVersionInfo(Target).FileMinorPart > 2)
                        throw new IOException("This update requires a Scribe 1.x installation.");
                    Install();
                }
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var guard = new Mutex(false,SetupMutex,out first))
        {
            if (!first) { MessageBox.Show("Setup is already running.","Scribe"); return 1; }
            var form = new Form { Text="Scribe 1.1 Setup", StartPosition=FormStartPosition.CenterScreen,
                Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath), FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false, MinimizeBox=false, BackColor=Color.Black, AutoScaleMode=AutoScaleMode.Dpi,
                AutoScaleDimensions=new SizeF(96,96), ClientSize=new Size(530,352) };
            var ink=Color.White;
            var muted=Color.Silver;
            var header = new Panel { Location=new Point(0,0), Size=new Size(530,90), BackColor=Color.FromArgb(14,14,14) };
            header.Controls.Add(new PictureBox { Image=new Icon(form.Icon,48,48).ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Bounds=new Rectangle(25,21,48,48) });
            header.Controls.Add(new Label { Text="Scribe", Font=new Font("Segoe UI",20,FontStyle.Bold),ForeColor=Color.White,Bounds=new Rectangle(86,22,280,52) });
            header.Controls.Add(new Label { Text="Version 1.1.5   /   Windows x64",TextAlign=ContentAlignment.MiddleRight,ForeColor=muted,Font=new Font("Segoe UI",10), Bounds=new Rectangle(303,25,200,40) });
            var title=new Label { Text="Install Scribe for this account",Font=new Font("Segoe UI",14,FontStyle.Bold),ForeColor=ink,Bounds=new Rectangle(24,111,485,35) };
            var detail = new Label {Text="Offline transcription and translation are included. Existing sessions stay on this PC.", ForeColor=muted,Font=new Font("Segoe UI",10.5f),Bounds=new Rectangle(25,153,480,64)};
            var path = new Label { Text=Root, AutoEllipsis=true, ForeColor=ink,Font=new Font("Segoe UI",9),Bounds=new Rectangle(26,221,480,29) };
            var progress = new ProgressBar { Style=ProgressBarStyle.Marquee,Visible=false,Bounds=new Rectangle(27,256,475,6) };
            var go = new Button {Text="Install and open", Font=new Font("Segoe UI",10,FontStyle.Bold),BackColor=Color.White,ForeColor=Color.Black, FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(328,282,175,45)};
            go.FlatAppearance.BorderSize=0;
            var cancel = new Button {Text="Cancel",Font=new Font("Segoe UI",10),ForeColor=ink,FlatStyle=FlatStyle.Flat,Bounds=new Rectangle(211,282,105,45), DialogResult=DialogResult.Cancel};
            cancel.FlatAppearance.BorderSize=0;
            cancel.FlatAppearance.MouseOverBackColor=Color.FromArgb(40,40,40);
            form.Controls.AddRange(new Control[]{header,title,detail,path,progress,go,cancel});
            form.AcceptButton=go;form.CancelButton=cancel;
            form.FormClosing += (s,e)=>{if(!go.Enabled)e.Cancel=true;};
            bool installed=false;
            go.Click += async (sender,e)=>{
                go.Enabled=cancel.Enabled=false;
                progress.Visible=true;
                title.Text="Installing Scribe…";
                try
                {
                    if(!Environment.Is64BitOperatingSystem)throw new IOException("Scribe needs 64-bit Windows.");
                    if(!installed)await Task.Run((Action)Install);
                    installed=true;
                    Process.Start(new ProcessStartInfo(Target){WorkingDirectory=Root,UseShellExecute=false});
                    go.Enabled=true;
                    form.Close();
                }
                catch(Exception ex)
                {
                    progress.Visible=false;
                    title.Text=installed?"Scribe installed. Launch failed.":"Installation could not finish";
                    detail.Text=ex.Message;
                    go.Text=installed?"Open Scribe":"Try again";
                    go.Enabled=cancel.Enabled=true;
                }
            };
            Application.Run(form);
            return installed?0:1;
        }
    }
#endif
}
