namespace Scribe;

// Keep native translation and its memory lifetime separate from live recognition.
internal sealed class PhraseTranslationException(string message) : IOException(message);

internal sealed class TranslationWorker : IDisposable
{
    sealed record Reply(string? Text, string? Error = null);
    readonly Process process;
    bool disposed;
    public TranslationWorker(string target)
    {
        if (!Translator.Languages.ContainsKey(target)) throw new ArgumentException("Unknown target language.");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Scribe.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("--translate-worker");
        start.ArgumentList.Add(target);
        process = Process.Start(start) ?? throw new IOException("Could not start the translator.");
    }

    internal static int Run(string target)
    {
        try
        {
            if (!Translator.Languages.ContainsKey(target)) return 2;
            using var input = new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            using var output = new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) { AutoFlush = true };
            using var engine = new Translator(Math.Clamp(Environment.ProcessorCount / 4,1,3));
            while (input.ReadLine() is string request)
            {
                var text = JsonSerializer.Deserialize<string>(request) ?? "";
                Reply result;
                try { result = new(engine.Translate(text,target,CancellationToken.None)); }
                catch (InvalidDataException e) { result = new(null,e.Message); }
                output.WriteLine(JsonSerializer.Serialize(result));
            }
            return 0;
        }
        catch (Exception) { return 1; }
    }

    internal async Task<string> ConvertAsync(string text, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(text).AsMemory(),timeout.Token).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
        var reply = await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
        var translated = reply == null ? null : JsonSerializer.Deserialize<Reply>(reply);
        if (translated?.Error != null) throw new PhraseTranslationException(translated.Error);
        if (translated == null) throw new IOException("The offline translator closed unexpectedly.");
        if (string.IsNullOrWhiteSpace(translated.Text) && !string.IsNullOrWhiteSpace(text))
            throw new PhraseTranslationException("The translator returned no text for this phrase.");
        return translated.Text ?? "";
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
}
