namespace Scribe;

internal static class StorageChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        var isolated = Path.Combine(root, "storage-" + Guid.NewGuid().ToString("N"));
        var session = new Session
        {
            Folder = Path.Combine(isolated, Guid.NewGuid().ToString("N")),
            Lines = [new Line(0, 2000, "Stored phrase")],
            Complete = true
        };
        Library.Save(session);
        Library.Save(session);
        var snapshot = Path.Combine(session.Folder, "session.json");
        File.WriteAllText(snapshot, "{\"Complete\":true}");
        var recovered = Library.Load(isolated, out int damaged).Single();
        check(damaged == 1 && recovered.FromBackup && recovered.Lines.SequenceEqual(session.Lines)
            && recovered.Duration == 2000, "missing transcript falls back to snapshot with repaired duration");
        Library.Save(recovered);
        var copy = File.ReadAllBytes(snapshot);
        try
        {
            LibraryArchive.Write(recovered, snapshot, Guid.NewGuid().ToString());
            throw new Exception("Archive replaced session data.");
        }
        catch (IOException)
        {
            check(File.ReadAllBytes(snapshot).SequenceEqual(copy), "archive cannot overwrite a session snapshot");
        }
    }
}
