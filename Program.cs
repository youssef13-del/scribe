using System.Windows;
namespace Scribe;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args is ["--translate-worker", var target])
            return TranslationWorker.Run(target);
        if (args is ["--nano-worker", var n] && int.TryParse(n, out int threads))
            return NanoWorker.Run(threads);
        if (args is ["--speech-checks", var dir])
            return SpeechChecks.Run(Path.GetFullPath(dir));
        if (args.Length == 2 && args[0] == "--self-test")
        {
            try
            {
                return Tests.Run(Path.GetFullPath(args[1]));
            }
            catch (Exception) { return 2; }
        }
        try
        {
            using var single = new Mutex(true, @"Local\ScribeRecorder_6356EE49", out var first);
            if (!first)
            {
                MessageBox.Show("Scribe is already open.", "Scribe");
                return 0;
            }
            var app = new Application();
            var window = new MainWindow();
            app.DispatcherUnhandledException += (_, e) =>
            {
                if (e.Exception is OutOfMemoryException or AccessViolationException)
                    return;
                e.Handled = true;
                window.Warn(e.Exception.Message);
            };
            return app.Run(window);
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "Scribe could not start"); return 1; }
    }
}
