using System.Text.Json.Serialization;

namespace Scribe;

public record Cue(int Start, int End, string Text);

public record Line(int Start, int End, string Text, string Speaker = "", bool Star = false)
{
    [JsonIgnore] public TranslationDisplay Rendering => TranslationDisplay.For(this);
    public bool Highlight
    {
        get; init;
    }
    public string Annotation { get; init; } = "";
    [JsonIgnore] public string Time => Session.Clock(Start);
    [JsonIgnore] public string Author => Speaker.Length == 0 ? "" : Speaker + "   ";
    [JsonIgnore] public string Display => (Speaker.Length == 0 ? "" : Speaker + ": ") + Text;
    [JsonIgnore] public string Mark => Star ? "★" : "☆";
}

public class Session
{
    public bool Favorite
    {
        get; set;
    }
    public string Tags { get; set; } = "";
    public string Collection { get; set; } = "";
    public string Title { get; set; } = "Session " + DateTime.Now.ToString("dd MMM · HH:mm");
    public DateTime Created { get; set; } = DateTime.Now;
    public int Duration
    {
        get; set;
    }
    public string Source { get; set; } = "";
    public string Language { get; set; } = "auto";
    public bool Translate
    {
        get; set;
    }
    public string TargetLanguage { get; set; } = "en";
    public Dictionary<int, TranslatedPhrase> Translations { get; set; } = new();
    public string Notes { get; set; } = "";
    // A parseable but truncated snapshot without Lines must not hide the backup.
    [JsonRequired] public List<Line> Lines { get; set; } = new();
    public bool Complete
    {
        get; set;
    }
    [JsonIgnore]
    public bool FromBackup
    {
        get; set;
    }
    [JsonIgnore] public string Folder { get; set; } = "";
    [JsonIgnore] public string AudioPath => Path.Combine(Folder, "audio.wav");
    [JsonIgnore]
    public string Detail => Created.ToString("dd MMM  HH:mm") + "    ·    " +
        (Complete ? Clock(Duration) : "Partial");
    public static string Clock(int ms) { var time = TimeSpan.FromMilliseconds(Math.Max(0,ms)); return $"{(int)time.TotalHours:D2}:{time.Minutes:D2}:{time.Seconds:D2}"; }
    static string Stamp(int ms, bool srt) => Clock(ms) + (srt ? "," : ".") + (ms % 1000).ToString("000");
    public string Export(string format)
    {
        var b = new StringBuilder();
        if (format == "json")
            return JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        if (format == "vtt")
            b.AppendLine("WEBVTT").AppendLine();
        if (format == "md")
            b.AppendLine("# " + Title).AppendLine();
        int number = 0;
        foreach (var line in Lines)
        {
            if (format is "srt" or "vtt")
            {
                bool srt = format == "srt";
                if (srt)
                    b.AppendLine((++number).ToString());
                b.AppendLine(Stamp(line.Start, srt) + " --> " + Stamp(line.End, srt))
                 .AppendLine(System.Net.WebUtility.HtmlEncode(line.Display)).AppendLine();
            }
            else if (format == "md")
                b.AppendLine("**" + line.Time + "** " + (line.Star ? "★ " : "") + line.Display).AppendLine();
            else
                b.AppendLine(line.Display);
        }
        if (format == "md" && Notes.Length > 0)
            b.AppendLine("## Notes").AppendLine().AppendLine(Notes);
        return b.ToString();
    }
}

public static class Library
{
    internal static Session Validate(Session? session)
    {
        if (session is not { Title: not null, Notes: not null, Source: not null, Language: not null, Lines: not null, Duration: >= 0 }
            || session.Lines.Any(line => line is not { Text: not null, Speaker: not null, Annotation: not null, Start: >= 0 }
                || line.End <= line.Start))
            throw new InvalidDataException("Invalid session data.");
        session.Translations ??= new();
        session.TargetLanguage ??= "en";
        session.Tags ??= "";
        session.Collection ??= "";
        if (session.Lines.Count > 0)
            session.Duration = Math.Max(session.Duration, session.Lines.Max(line => line.End));
        return session;
    }

    // Never follow links when appending to session-owned files or opening a replay.
    internal static void CheckSessionFiles(string folder)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Cannot access a linked session.");
        foreach (var name in OwnedFiles)
        {
            var info = new FileInfo(Path.Combine(folder, name));
            if (info.Attributes != (FileAttributes)(-1) && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Cannot access linked session data.");
        }
    }
    internal static readonly string[] OwnedFiles =
        ["session.json", "session.bak", "speech.jsonl", "transcript.txt", "audio.wav", "microphone.wav", "playback.wav", "revisions.json", "source.json"];
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scribe", "sessions");

    public static List<Session> Load(string root, out int damaged)
    {
        var results = new List<Session>();
        damaged = 0;
        string[] folders;
        try
        {
            Directory.CreateDirectory(root);
            folders = Directory.GetDirectories(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still allow startup. Save verifies storage before starting capture.
            damaged++;
            return results;
        }
        foreach (var folder in folders)
        {
            if (!Guid.TryParseExact(Path.GetFileName(folder), "N", out _))
                continue;
            try
            {
                CheckSessionFiles(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                damaged++;
                continue;
            }
            Session? session = null;
            foreach (var file in new[] { "session.json", "session.bak" })
            {
                try
                {
                    using var snapshot = File.OpenRead(Path.Combine(folder, file));
                    var s = Validate(JsonSerializer.Deserialize<Session>(snapshot));
                    if (file.EndsWith(".bak"))
                    {
                        s.Complete = false;
                        s.FromBackup = true;
                    }
                    session = s;
                    break;
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
                {
                    if (file == "session.json")
                        damaged++;
                }
            }
            // A complete snapshot contains every line and any subsequent edits.
            // Never let an unreadable journal hide an otherwise usable session.
            var orphan = session == null;
            session ??= new Session { Title = "Recovered recording", FromBackup = true };
            session.Folder = folder;
            if (!session.Complete)
            {
                try
                {
                    if (orphan)
                        session.Created = Directory.GetCreationTime(folder);
                    var journal = Path.Combine(folder, "speech.jsonl");
                    if (File.Exists(journal))
                        Replay(session, journal);
                    // Recovered sessions can include trailing silence or unprocessed speech.
                    if (File.Exists(session.AudioPath))
                    {
                        long ms = (new FileInfo(session.AudioPath).Length - 44) / 32;
                        if (ms is > 0 and < 86400000)
                            session.Duration = Math.Max(session.Duration, (int)ms);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!session.FromBackup)
                        damaged++;
                }
            }
            if (!orphan || session.Lines.Count > 0 || session.Duration > 0)
                results.Add(session);
        }
        return results.OrderByDescending(s => s.Created).ToList();
    }
    static void Replay(Session session, string journal)
    {
        // The journal is append-only, with one entry per original phrase.
        // Indexes refer to the original list, even after a missing or torn row.
        var next = session.Lines.Count;
        foreach (var row in File.ReadLines(journal))
        {
            try
            {
                var entry = JsonSerializer.Deserialize<Entry>(row);
                if (entry == null || entry.Index < next || entry.Index == int.MaxValue ||
                    entry.Value is not { Text: not null, Speaker: not null, Annotation: not null } line ||
                    line.Start < 0 || line.End <= line.Start)
                    continue;
                // A saved recovery may have skipped broken rows, so its list
                // count can be smaller than the highest journal index.
                if (session.Lines.Count > 0 && line.Start < session.Lines[^1].End)
                    continue;
                session.Lines.Add(line);
                session.Duration = Math.Max(session.Duration, line.End);
                next = entry.Index + 1;
            }
            catch (JsonException) { /* Preserve valid lines around damaged writes. */ }
        }
    }
    public static void Write(string path, string data, string? backup = null)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                writer.Write(data);
                writer.Flush();
                stream.Flush(true);
            }
            if (backup != null && File.Exists(path))
                File.Replace(tmp, path, backup);
            else
                File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    record Entry(int Index, Line Value);
    public static void Append(Session s, List<Line> batch)
    {
        CheckSessionFiles(s.Folder);
        int first = s.Lines.Count - batch.Count;
        using (var stream = new FileStream(Path.Combine(s.Folder, "speech.jsonl"), FileMode.Append, FileAccess.Write, FileShare.Read))
        {
            foreach (var line in batch)
            {
                JsonSerializer.Serialize(stream, new Entry(first++, line));
                stream.WriteByte(10);
            }
            stream.Flush(true);
        }
        File.AppendAllLines(Path.Combine(s.Folder, "transcript.txt"), batch.Select(l => l.Display));
    }
    public static void Save(Session s)
    {
        if (string.IsNullOrEmpty(s.Folder))
            throw new InvalidOperationException("Start a session first.");
        Directory.CreateDirectory(s.Folder);
        CheckSessionFiles(s.Folder);
        Write(Path.Combine(s.Folder, "session.json"), JsonSerializer.Serialize(s), s.FromBackup ? null : Path.Combine(s.Folder, "session.bak"));
        s.FromBackup = false;
        Write(Path.Combine(s.Folder, "transcript.txt"), s.Export("txt"));
    }
}
