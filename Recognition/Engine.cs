using System.Buffers;
using System.Security.Cryptography;

namespace Scribe;

static class Engine
{
    internal const string Model = "cohere-transcribe-2-nano.int8.onnx";
    // Index zero selects language detection. The worker reads this index once per session.
    static readonly string[] Languages = ["auto", "ar", "de", "el", "en", "es", "fr", "it", "ja", "ko", "nl", "pl", "pt", "vi", "zh"];
    internal static IReadOnlyList<string> SpokenLanguages { get; } = Array.AsReadOnly(Languages);

    static byte LanguageIndex(string language)
    {
        int index = Array.IndexOf(Languages, language);
        if (index < 0)
            throw new ArgumentException("Choose a supported spoken language.", nameof(language));
        return (byte)index;
    }
    static readonly string Root = Path.Combine(AppContext.BaseDirectory, "engine");
    static readonly string Worker = Path.Combine(AppContext.BaseDirectory, "Scribe.exe");
    static readonly (string Name, string Hash)[] Components = [
        (Model,"74a9968c0c22901cf722f6ed9db641baa3e9023f4b00e04a88fee9fb99823524")
    ];
    static readonly Dictionary<string, (long, DateTime)> Verified = new();
    static readonly string[] RuntimeFiles =
        ["onnxruntime.dll", "Microsoft.ML.OnnxRuntime.dll", "System.Numerics.Tensors.dll"];
    public static bool Ready => File.Exists(Worker)
        && RuntimeFiles.All(name => File.Exists(Path.Combine(AppContext.BaseDirectory, name)))
        && Components.All(c => File.Exists(Path.Combine(Root, c.Name)));

    public static async Task VerifyAsync(string language, CancellationToken token)
    {
        LanguageIndex(language);
        if (!Ready)
            throw new FileNotFoundException("Offline transcription files are missing. Reinstall Scribe.");
        foreach (var (name, hash) in Components)
        {
            token.ThrowIfCancellationRequested();
            var info = new FileInfo(Path.Combine(Root, name));
            var stamp = (info.Length, info.LastWriteTimeUtc);
            lock (Verified)
            if (Verified.TryGetValue(name, out var previous) && previous == stamp)
                continue;
            await using var file = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 131072, true);
            var actual = await SHA256.HashDataAsync(file, token).ConfigureAwait(false);
            if (!Convert.ToHexString(actual).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Offline transcription files are damaged. Reinstall Scribe.");
            lock (Verified)
                Verified[name] = stamp;
        }
    }

    // One native process per recording. Length-prefixed PCM and UTF-8 use anonymous pipes.
    internal sealed class Live : IDisposable
    {
        readonly Process process;
        readonly Stream input, output;
        bool ready;
        byte languageIndex;
        public string Language
        {
            get => Languages[languageIndex];
            set
            {
                if (ready)
                    throw new InvalidOperationException("Start a new session to change the spoken language.");
                languageIndex = LanguageIndex(value);
            }
        }
        readonly Action<string>? preview;
        public Live(Action<string>? preview = null, int threads = 0)
        {
            this.preview = preview;
            var start = new ProcessStartInfo(Worker)
            {
                WorkingDirectory = Root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            start.ArgumentList.Add("--nano-worker");
            start.ArgumentList.Add((threads > 0 ? threads : Preferences.Automatic).ToString());
            process = Process.Start(start) ?? throw new IOException("Cannot start offline transcription.");
            try
            {
                input = process.StandardInput.BaseStream;
                output = process.StandardOutput.BaseStream;
                process.BeginErrorReadLine();
            }
            catch
            {
                Dispose();
                throw;
            }
        }
        public (TimeSpan Cpu, long Bytes)? Usage()
        {
            try
            {
                process.Refresh();
                return (process.TotalProcessorTime, process.WorkingSet64);
            }
            catch (Exception) { return null; }
        }
        void Stop()
        {
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        public void Dispose()
        {
            Stop();
            input?.Dispose();
            output?.Dispose();
            process.Dispose();
        }
        public async Task<List<Cue>> RecognizeAsync(short[] samples, SpeechContext context, bool translate, CancellationToken token)
        {
            // Translation, when enabled, runs on the transcript outside this speech worker.
            if (samples.Length is < 320 or > 560000 || context.PrefixSamples < 0 || context.PrefixSamples >= samples.Length)
                throw new InvalidDataException("Unsupported audio segment.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            using var cancel = timeout.Token.Register(Stop);
            var header = new byte[4];
            try
            {
                if (!ready)
                {
                    await output.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                    if (!header.AsSpan().SequenceEqual("NAN2"u8))
                        throw new InvalidDataException("Incorrect offline runtime.");
                    // A prewarmed worker may have started before the user chose a language.
                    header[0] = languageIndex;
                    await input.WriteAsync(header.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
                    ready = true;
                }
                // Reuse the large transfer buffer during live updates. Clear
                // speech bytes before returning memory to the shared pool.
                int size = sizeof(int) + samples.Length * sizeof(short);
                byte[] packet = ArrayPool<byte>.Shared.Rent(size);
                try
                {
                    BitConverter.TryWriteBytes(packet, samples.Length);
                    MemoryMarshal.AsBytes(samples.AsSpan()).CopyTo(packet.AsSpan(sizeof(int)));
                    await input.WriteAsync(packet.AsMemory(0, size), timeout.Token).ConfigureAwait(false);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(packet, clearArray: true);
                }
                await input.FlushAsync(timeout.Token).ConfigureAwait(false);
                return await ReadFrames(output, preview, (samples.Length - context.PrefixSamples) / 16, timeout.Token, context).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException("Transcription took too long.");
                throw new IOException("The local transcription process stopped unexpectedly.", ex);
            }
        }
    }
    internal static async Task<List<Cue>> ReadFrames(Stream stream, Action<string>? preview, int duration, CancellationToken ct, SpeechContext context = default)
    {
        byte[] header = new byte[4];
        while (true)
        {
            await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            int size = BitConverter.ToInt32(header);
            if (size is < -131072 or > 131072)
                throw new InvalidDataException("Invalid transcription frame.");
            var bytes = new byte[Math.Abs(size)];
            await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(bytes);
            if (size >= 0)
            {
                preview?.Invoke("");
                return Parse(context.Reconcile(text), duration);
            }
            if (!text.Contains('\uFFFD') && !text.Contains('\0'))
                preview?.Invoke(context.Reconcile(text.Trim()));
        }
    }
    internal static List<Cue> Parse(string data, int duration)
    {
        var text = data.Trim();
        if (text.Length == 0)
            return [];
        if (text.Length > 32768 || text.Contains('\0') || text.StartsWith("[ERROR]") || text.Contains('\uFFFD'))
            throw new InvalidDataException("Invalid transcription output.");
        return [new Cue(0, duration, text)];
    }
}
