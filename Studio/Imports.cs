using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Scribe;

record ImportSource(string Path, long Size, long Modified)
{
    static string FileName(Session s) => System.IO.Path.Combine(s.Folder, "source.json");
    public static bool CanResume(Session s) => !s.Complete && s.Folder.Length > 0 && File.Exists(FileName(s));
    public static void Store(Session s, string path)
    {
        var f = new FileInfo(path);
        Library.Write(FileName(s), JsonSerializer.Serialize(new ImportSource(f.FullName, f.Length, f.LastWriteTimeUtc.Ticks)));
    }
    public static void Forget(Session s)
    {
        try
        {
            File.Delete(FileName(s));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    public static string Resolve(Session s)
    {
        var record = JsonSerializer.Deserialize<ImportSource>(File.ReadAllText(FileName(s))) ?? throw new InvalidDataException();
        var f = new FileInfo(record.Path);
        if (!f.Exists || f.Length != record.Size || f.LastWriteTimeUtc.Ticks != record.Modified)
            throw new IOException("The original file has moved or changed. Import it as a new session.");
        return f.FullName;
    }
}

public partial class MainWindow
{
    int batchCount, batchIndex;
    bool haltQueue;
    async Task ImportMany(string[] paths)
    {
        if (Busy || batchCount != 0 || paths.Length == 0 || !Save())
            return;
        var files = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 1)
        {
            await Start(files[0]);
            return;
        }
        if (!Confirm($"Import {files.Length} files as separate sessions? Stopping cancels the remaining queue."))
            return;
        string prefix = Saved ? "" : TitleBox.Text.Trim();
        batchCount = files.Length;
        haltQueue = false;
        int unfinishedTranslations = 0;
        try
        {
            foreach (var file in files)
            {
                if (closed || closeWhenDone || haltQueue || !Save())
                    break;
                batchIndex++;
                LoadSession(new Session());
                if (prefix.Length != 0) TitleBox.Text = $"{prefix[..Math.Min(92, prefix.Length)]} {batchIndex:D2}";
                await Start(file);
                if (current.Translate && current.Translations.Count < current.Lines.Count) unfinishedTranslations++;
                if (!current.Complete)
                    break;
            }
            if (!closed && current.Complete)
                Status.Text = unfinishedTranslations == 0 ? $"Imported {batchIndex} files." : $"Imported {batchIndex} files. {unfinishedTranslations} sessions have unfinished translations. Open them to retry.";
        }
        finally { batchIndex = batchCount = 0; }
    }
    async void ResumeClick(object sender, RoutedEventArgs e)
    {
        if (Busy || !ImportSource.CanResume(current) || !Save())
            return;
        try
        {
            var file = ImportSource.Resolve(current);
            var at = current.Lines.LastOrDefault()?.End ?? 0;
            if (Confirm($"Continue from {Session.Clock(at)} in a new session? The partial session will stay in your library.\n\n{file}"))
                await Start(file, current);
        }
        catch (Exception ex) { Warn(ex.Message); }
    }
}
