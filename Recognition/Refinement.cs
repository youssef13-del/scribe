namespace Scribe;

static class Refinement
{
    internal static async Task<List<Line>> Run(string audio, bool gpu, bool speakers, CancellationToken token)
    {
        var python = Path.Combine(Path.GetDirectoryName(Library.Root)!, "refine", "Scripts", "python.exe");
        if (!File.Exists(python)) throw new IOException("Install the optional local refinement environment. See docs/Studio.md.");
        var start = new ProcessStartInfo(python)
        {
            UseShellExecute=false, RedirectStandardOutput=true, CreateNoWindow=true,
            ArgumentList = { "-I", Path.Combine(AppContext.BaseDirectory,"Recognition","refine.py"),
                audio, gpu ? "cuda" : "cpu", speakers ? "yes" : "no" }
        };
        using var worker = Process.Start(start) ?? throw new IOException("Could not start the local worker.");
        using var cancel = token.Register(() => { try { worker.Kill(true); } catch (InvalidOperationException) { } });
        var json = await worker.StandardOutput.ReadToEndAsync(token);
        await worker.WaitForExitAsync(token);
        if (worker.ExitCode != 0) throw new IOException("Refinement failed. Check local models and dependencies or try CPU mode.");
        var words = JsonSerializer.Deserialize<List<Line>>(json);
        if (words == null || words.Count == 0) throw new InvalidDataException("No words found.");
        return words;
    }
}
