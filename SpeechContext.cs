namespace Scribe;

// Filter only the recognition path. Replay keeps the original samples.
sealed class RumbleFilter
{
    public RumbleFilter Copy() => (RumbleFilter)MemberwiseClone();
    double last, filtered;
    bool initialized;
    public short Next(short sample)
    {
        if (!initialized)
        {
            last = sample;
            initialized = true;
        }
        // One-pole 65 Hz high-pass at 16 kHz.
        filtered = .975 * (filtered + sample - last);
        last = sample;
        return (short)Math.Clamp(filtered, short.MinValue, short.MaxValue);
    }
}

readonly record struct SpeechContext(string Prior, string Hints, int PrefixSamples)
{
    static readonly Regex Words = new(@"[\p{L}\p{N}][\p{L}\p{M}\p{N}'’\-]*", RegexOptions.Compiled);
    public string Reconcile(string text)
    {
        if (PrefixSamples == 0 || string.IsNullOrWhiteSpace(Prior) || string.IsNullOrWhiteSpace(text))
            return text;
        // A repeated phrase after a sentence boundary can be intentional.
        if (Prior.TrimEnd()[^1] is '.' or '!' or '?' or '\u061f' or '\u3002' or '\uff01' or '\uff1f')
            return text;
        var a = Words.Matches(Prior).Cast<Match>().TakeLast(3).ToArray();
        var b = Words.Matches(text).Cast<Match>().Take(4).ToArray();
        // Never remove a whole utterance or a short single-word repetition.
        for (int n = Math.Min(a.Length, b.Length - 1); n >= 2; n--)
        {
            bool equal = true;
            for (int i = 0; i < n; i++)
                if (!string.Equals(a[a.Length - n + i].Value, b[i].Value, StringComparison.OrdinalIgnoreCase))
                {
                    equal = false;
                    break;
                }
            if (equal)
                return text[b[n].Index..];
        }
        return text;
    }
}

sealed class PhraseHistory
{
    long end = -1;
    int epoch = -1;
    short[] tail = [];
    string previous = "";
    RumbleFilter filter = new();

    public PhraseHistory Snapshot()
    {
        var copy = (PhraseHistory)MemberwiseClone();
        copy.filter = filter.Copy();
        return copy;
    }

    public (short[] Audio, SpeechContext Context) Prepare(Chunk chunk, short[] samples)
    {
        long gap = chunk.FirstSample - end;
        bool nearby = epoch == chunk.Epoch && gap >= 0 && gap < 16000;
        if (!nearby)
            previous = "";
        bool connected = nearby && gap == 0;
        if (!connected)
            filter = new();
        int prefix = connected ? Math.Min(tail.Length, samples.Length / 2) : 0;
        var audio = new short[prefix + samples.Length];
        if (prefix > 0)
            tail.AsSpan(tail.Length - prefix).CopyTo(audio);
        for (int i = 0; i < samples.Length; i++)
            audio[prefix + i] = filter.Next(samples[i]);
        tail = chunk.EndsInSpeech ? audio[^Math.Min(5120, samples.Length)..] : [];
        epoch = chunk.Epoch;
        end = chunk.FirstSample + samples.Length;
        return (audio, new SpeechContext(previous, "", prefix));
    }
    public void Commit(List<Line> lines) => previous = lines.Count == 0 ? "" : lines[^1].Text;
}
