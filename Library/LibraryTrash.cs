namespace Scribe;

// Same-volume directory renames keep audio, backups and the import journal together.
// The regular loader ignores non-GUID names, including the Trash directory.
internal static class LibraryTrash
{
    internal sealed record Result(List<Session> Moved, List<string> Errors);

    static string TrashPath(string root)
    {
        var path = Path.Combine(root, "Trash");
        foreach (var directory in new[] { root, path })
        {
            var info = new DirectoryInfo(directory);
            if (info.Attributes != (FileAttributes)(-1) && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("The library or Trash is a linked directory.");
        }
        return path;
    }

    internal static List<Session> Read(string root)
    {
        var trash = TrashPath(root);
        if (!Directory.Exists(trash)) return [];
        return Library.Load(trash, out _);
    }

    internal static Result Transfer(string root, IEnumerable<Session> selected, bool restore)
    {
        var result = new Result([], []);
        var trash = TrashPath(root);
        if (!restore) Directory.CreateDirectory(trash);
        var source = restore ? trash : root;
        var destination = restore ? root : trash;
        foreach (var session in selected.Distinct())
        {
            try
            {
                var id = Path.GetFileName(session.Folder);
                if (!Guid.TryParseExact(id, "N", out _) ||
                    !string.Equals(Path.Combine(source, id), session.Folder, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Invalid session location.");
                Library.CheckSessionFiles(session.Folder);
                var target = Path.Combine(destination, id);
                Directory.Move(session.Folder, target);
                result.Moved.Add(session);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                result.Errors.Add($"{session.Title} — {ex.Message}");
            }
        }
        return result;
    }

    internal static Result Purge(string root, IEnumerable<Session> selected)
    {
        var result = new Result([], []);
        var trash = TrashPath(root);
        foreach (var session in selected.Distinct())
        {
            try
            {
                string folder = session.Folder;
                var id = Path.GetFileName(folder);
                if (!Guid.TryParseExact(id, "N", out _) ||
                    !string.Equals(Path.Combine(trash, id), folder, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Only sessions in Trash can be deleted.");
                Library.CheckSessionFiles(folder);
                var files = new DirectoryInfo(folder).GetFileSystemInfos();
                if (files.Any(f => !Library.OwnedFiles.Contains(f.Name, StringComparer.OrdinalIgnoreCase) ||
                    (f.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0))
                    throw new IOException("Unexpected or protected files in this session. Restore it to inspect the folder.");
                // Leave the index available for retry if a media file is locked.
                foreach (var file in files.OrderBy(f => f.Name.Equals("session.json", StringComparison.OrdinalIgnoreCase)))
                    File.Delete(file.FullName);
                Directory.Delete(folder, false);
                result.Moved.Add(session);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                result.Errors.Add($"{session.Title} - {ex.Message}");
            }
        }
        return result;
    }

    // Update bound objects only after the filesystem operation returns to the UI thread.
    internal static void Apply(string root, List<Session> library, Result result, bool restore)
    {
        var target = restore ? root : Path.Combine(root, "Trash");
        foreach (var item in result.Moved)
            item.Folder = Path.Combine(target, Path.GetFileName(item.Folder));
        if (restore)
        {
            library.AddRange(result.Moved);
            library.Sort((a, b) => b.Created.CompareTo(a.Created));
        }
        else
        {
            var moved = result.Moved.ToHashSet();
            library.RemoveAll(moved.Contains);
        }
    }

    internal static void Check(string root, Action<bool,string> check)
    {
        string testRoot = Path.Combine(root, "trash-test-" + Guid.NewGuid().ToString("N"));
        Session Sample(string title) => new() { Title = title, Complete = true, Folder = Path.Combine(testRoot, Guid.NewGuid().ToString("N")) };
        var a = Sample("First");
        var b = Sample("Second");
        var other = Sample("Untouched");
        List<Session> sessions = [a, b, other];
        foreach (var session in sessions) Library.Save(session);
        File.WriteAllBytes(a.AudioPath, [1, 2, 3]);
        var invalid = Sample("Outside");
        invalid.Folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        var moved = Transfer(testRoot, [a, b, a, invalid], false);
        Apply(testRoot, sessions, moved, false);
        check(moved.Errors.Count == 1 && sessions.SequenceEqual([other]) &&
            Library.Load(testRoot, out _).Single().Title == other.Title, "bulk deletion isolates selected sessions and rejects foreign paths");
        var stored = Read(testRoot);
        check(stored.Count == 2 && File.ReadAllBytes(stored.Single(s => s.Title == a.Title).AudioPath).Length == 3,
            "Trash survives reload with replay audio intact");
        var collision = Path.Combine(testRoot, Path.GetFileName(a.Folder));
        Directory.CreateDirectory(collision);
        var rejected = Transfer(testRoot, [a], true);
        check(rejected.Moved.Count == 0 && rejected.Errors.Count == 1 && Directory.Exists(a.Folder),
            "restore refuses to overwrite an existing directory");
        Directory.Delete(collision);
        Apply(testRoot, sessions, Transfer(testRoot, stored, true), true);
        check(Read(testRoot).Count == 0 && sessions.Count == 3 && Library.Load(testRoot, out _).Count == 3,
            "batch restore returns sessions to library");
        Apply(testRoot, sessions, Transfer(testRoot, stored, false), false);
        var first = stored.Single(s => s.Title == a.Title);
        var second = stored.Single(s => s.Title == b.Title);
        File.WriteAllText(Path.Combine(second.Folder, "unrelated.txt"), "keep");
        var purged = Purge(testRoot, [first, first, second, other]);
        check(purged.Moved.Count == 1 && purged.Errors.Count == 2 && !Directory.Exists(first.Folder)
            && Read(testRoot).Single().Title == b.Title && Directory.Exists(other.Folder),
            "permanent delete is restricted to selected Trash sessions with known files");
    }
}
