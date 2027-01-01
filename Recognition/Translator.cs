using Microsoft.ML.OnnxRuntime;
using System.Numerics.Tensors;
using System.Security.Cryptography;

namespace Scribe;

// One instance per translation job. Reuse it across phrases on a background thread.
// SMaLL-100 conditions the encoder on the target language, not the source.
internal sealed class Translator : IDisposable
{
    static readonly string Root = Path.Combine(AppContext.BaseDirectory, "translator-engine");
    static readonly (string Name, long Size, string Hash)[] Files =
    [
        ("encoder.onnx", 287359609, "F6894B88890BB324E34BDCA0D0064F3B7A85C72E50C374F33AAD582B1A7FABCD"),
        ("decoder.onnx", 317356857, "4FCD300EA22E51DF57413952CFDDA64F0CB9461227082240BC225F568554D02D"),
        ("tokenizer.json", 7988527, "03D9E111731C2D71F39A2C2A88499743E4C251385D07F0384B4349A23BA54363")
    ];

    public static bool Ready => Files.All(f => File.Exists(Path.Combine(Root, f.Name)));
    public static IReadOnlyDictionary<string, string> Languages { get; } = LanguageNames();

    static Dictionary<string, string> LanguageNames()
    {
        const string codes = "af am ar ast az ba be bg bn br bs ca ceb cs cy da de el en es et fa ff fi fr fy ga gd gl gu ha he hi hr ht hu hy id ig ilo is it ja jv ka kk km kn ko lb lg ln lo lt lv mg mk ml mn mr ms my ne nl no ns oc or pa pl ps pt ro ru sd si sk sl so sq sr ss su sv sw ta th tl tn tr uk ur uz vi wo xh yi yo zh zu";
        static string Name(string code) => code switch
        {
            "ns" => "Northern Sotho", "ast" => "Asturian", "ceb" => "Cebuano",
            "ilo" => "Ilocano", "tl" => "Tagalog", "ss" => "Swati", "lg" => "Luganda",
            "zh" => "Chinese", "or" => "Odia", "tn" => "Tswana",
            _ => CultureInfo.GetCultureInfo(code).EnglishName
        };
        return codes.Split(' ').OrderBy(Name, StringComparer.Ordinal).ToDictionary(c => c, Name);
    }

    const int Eos = 2, MaxInput = 64, MaxOutput = 160;
    readonly Dictionary<string, int> ids = new(StringComparer.Ordinal);
    readonly Dictionary<(int, int), (int Rank, int Combined)> merges = new();
    readonly string[] vocab;
    readonly InferenceSession encoder, decoder;
    bool disposed;

    internal static void VerifyFiles()
    {
        // Check before handing the files to native code. The installer is self-contained.
        foreach (var (name, size, hash) in Files)
        {
            using var file = File.OpenRead(Path.Combine(Root, name));
            if (file.Length != size || Convert.ToHexString(SHA256.HashData(file)) != hash)
                throw new InvalidDataException("Translation files are damaged. Reinstall Scribe.");
        }
    }

    public Translator(int threads = 0)
    {
        VerifyFiles();
        using (var stream = File.OpenRead(Path.Combine(Root, "tokenizer.json")))
        using (var data = JsonDocument.Parse(stream))
        {
            var model = data.RootElement.GetProperty("model");
            var entries = model.GetProperty("vocab");
            vocab = new string[entries.GetPropertyCount()];
            foreach (var entry in entries.EnumerateObject())
            {
                int id = entry.Value.GetInt32();
                ids.Add(entry.Name, id);
                vocab[id] = entry.Name;
            }
            int rank = 0;
            foreach (var item in model.GetProperty("merges").EnumerateArray())
            {
                var pair = item.GetString()!;
                int split = pair.IndexOf(' ');
                string left = pair[..split], right = pair[(split + 1)..];
                if (ids.TryGetValue(left, out int a) && ids.TryGetValue(right, out int b)
                    && ids.TryGetValue(left + right, out int combined))
                    merges.TryAdd((a, b), (rank, combined));
                rank++;
            }
        }
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions
        {
            IntraOpNumThreads = Math.Clamp(threads > 0 ? threads : Environment.ProcessorCount / 2, 1, 4),
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            EnableMemoryPattern = false
        };
        options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
        encoder = new InferenceSession(Path.Combine(Root, "encoder.onnx"), options);
        try { decoder = new InferenceSession(Path.Combine(Root, "decoder.onnx"), options); }
        catch { encoder.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        encoder.Dispose();
        decoder.Dispose();
    }

    // SentencePiece BPE with a metaspace prefix. A long run of unspaced characters
    // is split into bounded pieces so a pasted URL cannot cause quadratic work.
    IEnumerable<int> Encode(string text)
    {
        foreach (var word in text.Normalize(NormalizationForm.FormKC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            string piece = "\u2581" + word;
            if (ids.TryGetValue(piece, out int token))
            {
                yield return token;
                continue;
            }
            var letters = piece.EnumerateRunes().Select(r => ids.GetValueOrDefault(r.ToString(), 3));
            foreach (var chunk in letters.Chunk(128))
            {
                var symbols = chunk.ToList();
                while (symbols.Count > 1)
                {
                    int best = int.MaxValue, index = -1, value = 0;
                    for (int i = 1; i < symbols.Count; i++)
                    {
                        if (!merges.TryGetValue((symbols[i - 1], symbols[i]), out var merge) || merge.Rank >= best)
                            continue;
                        best = merge.Rank;
                        index = i;
                        value = merge.Combined;
                    }
                    if (index < 0) break;
                    symbols[index - 1] = value;
                    symbols.RemoveAt(index);
                }
                foreach (int id in symbols) yield return id;
            }
        }
    }

    public string Translate(string text, string target, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (!Languages.ContainsKey(target) || !ids.TryGetValue("__" + target + "__", out int language))
            throw new ArgumentException("Choose a supported translation language.", nameof(target));
        if (string.IsNullOrWhiteSpace(text)) return "";
        // Preserve timestamps, numbers, punctuation and emoji without inventing speech.
        if (!text.EnumerateRunes().Any(Rune.IsLetter)) return text;
        var result = new StringBuilder();
        var batch = new List<int>(MaxInput);
        void Emit(int length)
        {
            token.ThrowIfCancellationRequested();
            long[] input = new long[length + 2];
            input[0] = language;
            for (int i = 0; i < length; i++) input[i + 1] = batch[i];
            input[^1] = Eos;
            string translated;
            try { translated = Decode(input, token); }
            catch (InvalidDataException) when (length >= 12)
            {
                // Retry a shorter clause with the same model. Never return truncated text.
                int middle = length/2;
                int split = batch.FindLastIndex(middle, middle, t => vocab[t].StartsWith('\u2581'));
                if (split < length/4) split = middle;
                Emit(split);
                Emit(length-split);
                return;
            }
            if (result.Length != 0 && target is not ("ja" or "zh")) result.Append(' ');
            result.Append(translated);
            batch.RemoveRange(0, length);
        }
        foreach (int id in Encode(text))
        {
            if (batch.Count == MaxInput)
            {
                int end = batch.FindLastIndex(t => IsSentenceEnd(vocab[t])) + 1;
                if (end < MaxInput / 2) end = batch.FindLastIndex(t => vocab[t].StartsWith('\u2581'));
                Emit(end < MaxInput / 2 ? MaxInput : end);
            }
            batch.Add(id);
        }
        if (batch.Count > 0) Emit(batch.Count);
        return result.ToString();
    }

    internal static bool IsSentenceEnd(string token) => token.Length > 0 && ".!?\u3002\uFF01\uFF1F\u061F\u2026".Contains(token[^1]);

    string Decode(long[] input, CancellationToken token)
    {
        using var options = new RunOptions();
        using var cancel = token.Register(() => options.Terminate = true);
        try
        {
            using var tokens = Tensor(input);
            using var mask = Tensor(Enumerable.Repeat(1L, input.Length).ToArray());
            using var encoded = encoder.Run(options, ["input_ids", "attention_mask"], [tokens, mask], ["last_hidden_state"]);
            var hidden = encoded.First();
            long[] generated = new long[MaxOutput + 1];
            generated[0] = Eos;
            var result = new StringBuilder();
            int limit = Math.Min(MaxOutput, input.Length * 4 + 20);
            bool complete = false;
            for (int step = 1; step <= limit; step++)
            {
                token.ThrowIfCancellationRequested();
                using var prefix = Tensor(generated.AsMemory(0, step));
                using var decoded = decoder.Run(options, ["input_ids", "encoder_attention_mask", "encoder_hidden_states"],
                    [prefix, mask, hidden], ["logits"]);
                var logits = decoded.First().GetTensorDataAsSpan<float>()[^vocab.Length..];
                int next = TensorPrimitives.IndexOfMax(logits);
                if (next == Eos && step > 1) { complete = true; break; }
                if (next is < 4 or >= 128004)
                    throw new InvalidDataException("Translation unavailable for this phrase.");
                generated[step] = next;
                result.Append(vocab[next]);
            }
            if (!complete || result.Length == 0) throw new InvalidDataException("Translation exceeded the phrase budget or produced no text.");
            return result.ToString().Replace('\u2581', ' ').Trim();
        }
        catch (OnnxRuntimeException) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
    }

    static OrtValue Tensor(Memory<long> values) =>
        OrtValue.CreateTensorValueFromMemory(OrtMemoryInfo.DefaultInstance, values, [1, values.Length]);
}
