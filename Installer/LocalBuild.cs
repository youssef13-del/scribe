using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyProduct("Scribe")]
[assembly: AssemblyTitle("Scribe local installer builder")]

class LocalBuild
{
    static int Main(string[] args)
    {
        bool check = args.Length==1 && args[0]=="--check";
        try
        {
            var assembly=Assembly.GetExecutingAssembly();
            string workspace=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScribeBuild","1.0.0");
            if(check) workspace=Path.Combine(Path.GetDirectoryName(assembly.Location),"..","obj","builder-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(workspace);
            Console.WriteLine("Scribe 1.0.0  |  Local installer builder");
            Console.WriteLine("Preparing source in "+workspace);
            using(var resource=assembly.GetManifestResourceStream("source"))
            using(var zip=new ZipArchive(resource,ZipArchiveMode.Read))
            {
                foreach(var entry in zip.Entries)
                {
                    string target=Path.GetFullPath(Path.Combine(workspace,entry.FullName));
                    if(!target.StartsWith(Path.GetFullPath(workspace)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) ||
                        Path.IsPathRooted(entry.FullName) || entry.FullName.Contains(":"))
                        throw new InvalidDataException();
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    for (var dir = Path.GetDirectoryName(target); ; dir = Path.GetDirectoryName(dir))
                    {
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                            throw new IOException("The build folder contains a link. Choose a clean local folder.");
                        if (String.Equals(dir, Path.GetFullPath(workspace), StringComparison.OrdinalIgnoreCase)) break;
                    }
                    if (File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("A source file is a link. Build stopped.");
                    using(var src=entry.Open())
                    using(var dst=File.Create(target)) src.CopyTo(dst);
                }
            }
            if(check) return 0;
            Console.WriteLine("Requires internet during the build and the .NET 10 x64 SDK.");
            Console.WriteLine("The resulting installer includes the model and runs offline.");
            string shell=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var start=new ProcessStartInfo(shell,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File Release.ps1");
            start.WorkingDirectory=workspace;
            start.UseShellExecute=false;
            using(var p=Process.Start(start))
            {
                p.WaitForExit();
                if(p.ExitCode!=0) throw new Exception("Build incomplete. Review the message above and rerun to retry.");
            }
            string name="Scribe-1.0.0-Offline-Setup.exe";
            string setup=Path.Combine(workspace,"dist",name);
            if(!File.Exists(setup)) throw new Exception("No verified setup found.");
            Console.WriteLine("Installer ready at "+setup);
            Process.Start("explorer.exe","/select,\""+setup+"\"");
            return 0;
        }
        catch(Exception e)
        {
            Console.Error.WriteLine(e.Message);
            if(!check && !Console.IsInputRedirected) { Console.WriteLine("Press Enter to close."); Console.ReadLine(); }
            return 1;
        }
    }
}
