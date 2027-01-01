using Microsoft.ML.OnnxRuntime;

namespace Scribe;

// Isolate native inference from the editor. One session per recording.
static class NanoWorker
{
    internal sealed class Vocabulary
    {
        readonly Dictionary<int, string> words = new();
        readonly HashSet<int> skip = new();
        readonly long[] prompt;
        readonly long[] languageTokens;
        public long[] SelectPrompt(byte index)
        {
            if (index >= languageTokens.Length)
                throw new InvalidDataException("Invalid spoken language.");
            prompt[^1] = languageTokens[index];
            return prompt;
        }
        public Vocabulary(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            foreach (var p in root.GetProperty("model").GetProperty("vocab").EnumerateObject())
                words[p.Value.GetInt32()] = p.Name;
            foreach (var token in root.GetProperty("added_tokens").EnumerateArray())
            {
                int id = token.GetProperty("id").GetInt32();
                words[id] = token.GetProperty("content").GetString()!;
                if (token.GetProperty("special").GetBoolean())
                    skip.Add(id);
            }
            var ids = words.ToDictionary(p => p.Value, p => (long)p.Key);
            prompt = new[] { "\u2581", "<|startofcontext|>", "<|startoftranscript|>", "<|pnc|>", "<|verbatim|>", "<|unklang|>" }
                .Select(s => ids[s]).ToArray();
            languageTokens = Engine.SpokenLanguages
                .Select(code => ids[code == "auto" ? "<|unklang|>" : $"<|{code}|>"]).ToArray();
        }
        public string Decode(IEnumerable<long> tokens)
        {
            var text = new StringBuilder();
            List<byte> bytes = new();
            void FlushBytes()
            {
                if (bytes.Count == 0)
                    return;
                text.Append(Encoding.UTF8.GetString(bytes.ToArray()));
                bytes.Clear();
            }
            foreach (long value in tokens)
            {
                int id = checked((int)value);
                if (skip.Contains(id))
                    continue;
                string s = words[id];
                if (s.Length == 6 && s.StartsWith("<0x", StringComparison.Ordinal) && s[5] == '>' &&
                    byte.TryParse(s.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                    bytes.Add(b);
                else
                {
                    FlushBytes();
                    text.Append(s.Replace('\u2581', ' '));
                }
            }
            FlushBytes();
            return text.ToString().Trim();
        }
    }

    public static int Run(int threads)
    {
        try
        {
            OrtEnv.Instance().DisableTelemetryEvents();
            using var options = new SessionOptions
            {
                IntraOpNumThreads = Math.Clamp(threads, 1, 32),
                InterOpNumThreads = 1,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                EnableMemoryPattern = false
            };
            options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            using var session = new InferenceSession(Path.Combine(AppContext.BaseDirectory, "engine", Engine.Model), options);
            var vocab = new Vocabulary(session.ModelMetadata.CustomMetadataMap["tokenizer"]);
            using var run = new RunOptions();
            using var input = new BinaryReader(Console.OpenStandardInput());
            using var output = new BinaryWriter(Console.OpenStandardOutput());
            output.Write("NAN2"u8);
            output.Flush();
            var tokens = vocab.SelectPrompt(input.ReadByte());
            using var prompt = OrtValue.CreateTensorValueFromMemory(tokens, new long[] { 1, tokens.Length });
            while (true)
            {
                int count = input.ReadInt32();
                if (count is < 320 or > 560000)
                    return 3;
                short[] pcm = new short[count];
                input.BaseStream.ReadExactly(MemoryMarshal.AsBytes(pcm.AsSpan()));
                float[] samples = Array.ConvertAll(pcm, x => x / 32768f);
                using var audio = OrtValue.CreateTensorValueFromMemory(samples, new long[] { 1, count });
                using var result = session.Run(run, new[] { "audio", "prompt" }, new[] { audio, prompt }, new[] { "token_ids" });
                var ids = result.First();
                var text = vocab.Decode(ids.GetTensorDataAsSpan<long>().ToArray());
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                output.Write(bytes.Length);
                output.Write(bytes);
                output.Flush();
            }
        }
        catch (EndOfStreamException) { return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 2; }
    }
}
