using System.Collections.Concurrent;

namespace Scribe;

// Keep the WAV playable up to the most recent checkpoint after an interruption.
sealed class WaveSink : IDisposable
{
    readonly BinaryWriter writer;
    long checkpoint;
    public WaveSink(string path)
    {
        writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        writer.Write("RIFF"u8);
        writer.Write(36);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(16000);
        writer.Write(32000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(0);
    }
    public void Write(short[] samples)
    {
        writer.Write(MemoryMarshal.AsBytes(samples.AsSpan()));
        if (writer.BaseStream.Position - checkpoint >= 32000)
            Flush();
    }
    public void Flush()
    {
        var stream = writer.BaseStream;
        var end = stream.Position;
        stream.Position = 4;
        writer.Write((uint)(end - 8));
        stream.Position = 40;
        writer.Write((uint)(end - 44));
        stream.Position = checkpoint = end;
        writer.Flush();
    }
    public void Dispose()
    {
        try
        {
            Flush();
        }
        finally { writer.Dispose(); }
    }
}

record Chunk(int Offset, short[] Samples)
{
    public bool IsDraft
    {
        get; init;
    }
    // Keep the exact sample position: the millisecond timestamp rounds down.
    public long FirstSample
    {
        get; init;
    }
    public int StoredLength
    {
        get; init;
    }
    public bool EndsInSpeech
    {
        get; init;
    }
    public int Epoch
    {
        get; init;
    }
}

// Measure 20 ms frames. Keep leading audio and split near quiet gaps, with a
// hard limit to bound recognition latency even for uninterrupted speech.
class Splitter(bool file, Action<Chunk> send, Func<bool>? backlogged = null, Func<bool>? fast = null, bool quick = false, Func<bool>? canPreview = null)
{
    readonly List<short> buffer = new();
    readonly List<(float Level, bool Active)> frames = new();
    int quiet, loud, lastDraft;
    int epoch;
    RumbleFilter detector = new();
    double energy, floor = 12;
    double recentPeak;
    long total;
    public int Milliseconds => (int)(total / 16);
    public float Peak
    {
        get; private set;
    }
    public void Add(short[] samples)
    {
        Peak = 0;
        foreach (short x in samples)
        {
            total++;
            buffer.Add(x);
            double filtered = detector.Next(x);
            energy += filtered * filtered;
            if (buffer.Count % 320 != 0)
                continue;
            var level = (float)Math.Sqrt(energy / 320);
            energy = 0;
            Peak = Math.Max(Peak, Math.Min(1, level / 4500));
            recentPeak = Math.Max(level, recentPeak * .94);
            double threshold = recentPeak < 26 ? 4 : Math.Clamp(floor * (loud > 0 ? 1.45 : 2.2), 18, 100);
            frames.Add((level, level > threshold));
            if (level > threshold)
            {
                loud++;
                quiet = 0;
            }
            else
            {
                quiet++;
                floor += .08 * (level - floor);
            }
            if (loud == 0 && buffer.Count > 8000)
            {
                buffer.RemoveRange(0, 3200);
                frames.RemoveRange(0, 10);
                continue;
            }
            bool busy = !file && backlogged?.Invoke() == true;
            // Offer a growing prefix only when the single recognizer is idle.
            // A preview never consumes samples or moves a phrase boundary.
            if (canPreview != null && !file && !busy && quiet < 6 && loud >= 12 && buffer.Count >= 7360 && buffer.Count - lastDraft >= 4160 &&
                SpeechLevel.PreviewReady(frames) &&
                canPreview())
            {
                lastDraft = buffer.Count;
                long first = total - buffer.Count;
                send(new Chunk((int)(first / 16), buffer.ToArray()) { FirstSample = first, Epoch = epoch, IsDraft = true });
            }
            if (file || !quick)
            {
                // Allow soft consonants and brief hesitations within a phrase.
                // End long silences even on imports instead of sending seconds of blank audio.
                if (quiet >= 30 || (quiet >= 14 && buffer.Count >= (file ? 96000 : 24000)) ||
                    (quiet >= 7 && buffer.Count >= (file ? 144000 : 48000)))
                    Flush();
                else if (buffer.Count >= (file ? 160000 : busy ? 112000 : 80000))
                    SplitAtValley();
                continue;
            }
            if ((!busy && loud >= 80 && fast?.Invoke() == true) || buffer.Count >= (busy ? 64000 : 38400) ||
               (quiet >= (busy ? 12 : 9) && buffer.Count >= (busy ? 32000 : 16000)) ||
               (quiet >= 6 && buffer.Count >= (busy ? 40000 : 25600)))
                Flush();
        }
    }
    public void Break()
    {
        Flush();
        epoch++;
        detector = new();
        floor = 12;
        recentPeak = 0;
    }
    void SplitAtValley()
    {
        // Prefer a dip in energy in the last second. Never discard the remainder.
        int cut = frames.Count;
        double best = double.MaxValue, totalLevel = 0;
        for (int i = frames.Count - 50; i < frames.Count; i++)
            totalLevel += frames[i].Level;
        for (int i = frames.Count - 50; i < frames.Count - 5; i++)
        {
            double level = frames[i - 1].Level + frames[i].Level + frames[i + 1].Level;
            if (level < best && level < totalLevel * .025)
            {
                best = level;
                cut = i + 1;
            }
        }
        if (cut == frames.Count)
        {
            Flush();
            return;
        }
        int length = cut * 320;
        long start = total - buffer.Count;
        var chunk = new Chunk((int)(start / 16), buffer.GetRange(0, length).ToArray())
        {
            FirstSample = start,
            Epoch = epoch,
            EndsInSpeech = true
        };
        lastDraft = 0;
        buffer.RemoveRange(0, length);
        frames.RemoveRange(0, cut);
        loud = frames.Count(f => f.Active);
        quiet = frames.AsEnumerable().Reverse().TakeWhile(f => !f.Active).Count();
        send(chunk);
    }
    public void Flush()
    {
        var start = total - buffer.Count;
        var chunk = loud >= 3 ? new Chunk((int)(start / 16), buffer.ToArray())
        {
            FirstSample = start,
            EndsInSpeech = quiet < 4,
            Epoch = epoch
        } : null;
        energy = 0;
        lastDraft = 0;
        buffer.Clear();
        frames.Clear();
        loud = quiet = 0;
        if (chunk != null)
            send(chunk);
    }
}

sealed class Recording : IDisposable
{
    readonly CancellationTokenSource stop = new(), cancel = new();
    // A generation change invalidates mixed audio queued before a pause or resume.
    int pauseGeneration;
    public int PauseGeneration => Volatile.Read(ref pauseGeneration);
    public bool Paused
    {
        get => (PauseGeneration & 1) != 0;
        set
        {
            int prior;
            do
            {
                prior = PauseGeneration;
                if (((prior & 1) != 0) == value) return;
            } while (Interlocked.CompareExchange(ref pauseGeneration, unchecked(prior+1), prior) != prior);
            Health.Reset();
        }
    }
    public volatile int Elapsed;
    public volatile float Level;
    internal (short[] Mic,short[] Output,int Epoch)? Pair;
    internal bool SplitTracks { get; init; }
    internal readonly SignalWatch Health=new();
    public volatile int Pending;
    public volatile int Processed;
    public volatile int MediaDuration;
    public Action<string>? Preview
    {
        get; init;
    }
    public int ResumeMs
    {
        get; init;
    }
    public Preferences Options { get; init; } = new();
    public bool Stopped => stop.IsCancellationRequested;
    public void Stop() => stop.Cancel();
    public void Abort()
    {
        cancel.Cancel();
        stop.Cancel();
    }
    public void Dispose()
    {
        stop.Dispose();
        cancel.Dispose();
    }

    // Wait for agreement across consecutive windows before displaying guesses.
    internal static string StableWords(string prior, string next)
    {
        if (prior.Length == 0 || next.Length == 0)
            return "";
        var a = prior.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var b = next.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int count = 0;
        static string Word(string s) => s.TrimEnd('.', ',', '!', '?', ':', ';', '\u061f', '\u060c', '\u3002');
        while (count < Math.Min(a.Length, b.Length))
        {
            var word = Word(a[count]);
            if (word.Length == 0 || !string.Equals(word, Word(b[count]), StringComparison.OrdinalIgnoreCase))
                break;
            count++;
        }
        if (count != 0)
            return string.Join(" ", b.Take(count));
        // Unspaced scripts can extend the first token on every update.
        int i = 0;
        while (i < Math.Min(prior.Length, next.Length) && prior[i] == next[i] &&
            prior[i] is >= '\u3040' and <= '\u30ff' or >= '\u3400' and <= '\u9fff')
            i++;
        return next[..i];
    }

    public async Task Run(Session session, string? file, bool mic, bool saveAudio, Action<List<Line>> append,
        Action<Action<short[]>, CancellationToken> source,
        Func<short[], SpeechContext, bool, CancellationToken, Task<List<Cue>>> recognize)
    {
        var token = cancel.Token;
        // File imports can wait. Live capture cannot. Keep a bounded memory
        // queue and reference existing WAV ranges only if the user chose replay.
        using var queue = new BlockingCollection<Chunk>(file != null ? 2 : saveAudio ? 4096 : 48);
        var history = new PhraseHistory();
        var lexicon = new Lexicon(Options.Terms);
        var focus = new VoiceFocus();
        int skip = checked(ResumeMs * 16);
        Processed = Elapsed = ResumeMs;
        var translate = session.Translate;
        int fastMode = 1, working = 0;
        long nextPreview = 0;
        string candidate = "", shown = "";
        var producer = Task.Run(() =>
        {
            try
            {
                using var wave = saveAudio ? new WaveSink(session.AudioPath) : null;
                bool split = wave != null && SplitTracks && file == null && Options.Tracks;
                using var micTrack = split ? new WaveSink(Path.Combine(session.Folder,"microphone.wav")) : null;
                using var outputTrack = split ? new WaveSink(Path.Combine(session.Folder,"playback.wav")) : null;
                var splitter = new Splitter(file != null, chunk =>
                {
                    if (chunk.IsDraft)
                    {
                        queue.TryAdd(chunk);
                        return;
                    }
                    if (ResumeMs > 0)
                        chunk = chunk with
                        {
                            Offset = chunk.Offset + ResumeMs,
                            FirstSample = chunk.FirstSample + ResumeMs * 16L
                        };
                    if (file != null)
                        queue.Add(chunk, token);
                    else
                    {
                        if (wave != null && queue.Count >= 6)
                        {
                            wave.Flush();
                            chunk = chunk with
                            {
                                Samples = [],
                                StoredLength = chunk.Samples.Length
                            };
                        }
                        if (!queue.TryAdd(chunk, 100, token))
                            throw new InvalidOperationException(wave != null
                                ? "Recognition fell behind. Recording stopped. Import the saved WAV to recover the remaining speech."
                                : "Recognition fell behind. Recording stopped. For longer sessions, enable Save audio for replay or close CPU-heavy apps.");
                    }
                    Pending = queue.Count;
                }, () => queue.Count > 0, () => Volatile.Read(ref fastMode) == 1, Options.Quick,
                    () => Preview != null && !Paused && !Stopped && Volatile.Read(ref working) == 0 &&
                        Stopwatch.GetTimestamp() >= Volatile.Read(ref nextPreview));
                try
                {
                    source(samples =>
                    {
                        // A normal live stop still drains frames captured before cancellation.
                        if (file != null) stop.Token.ThrowIfCancellationRequested();
                        token.ThrowIfCancellationRequested();
                        if (Paused)
                        {
                            Level = 0;
                            if (file == null)
                            {
                                splitter.Break();
                                return;
                            }
                            while (Paused)
                            {
                                stop.Token.ThrowIfCancellationRequested();
                                Thread.Sleep(40);
                            }
                        }
                        if (Elapsed >= 23 * 3600000)
                            throw new InvalidOperationException("Session limit reached. Start a new session.");
                        if(Pair is { } pair)
                        {
                            if(pair.Epoch!=PauseGeneration || (pair.Epoch&1)!=0) return;
                            if(split)
                            {
                                micTrack!.Write(pair.Mic.Length==samples.Length ? pair.Mic : pair.Mic[..samples.Length]);
                                outputTrack!.Write(pair.Output.Length==samples.Length ? pair.Output : pair.Output[..samples.Length]);
                            }
                        }
                        if(file==null && Options.Monitor) Health.Observe(samples);
                        wave?.Write(samples);
                        if (skip > 0)
                        {
                            int start = Math.Min(skip, samples.Length);
                            skip -= start;
                            if (start == samples.Length)
                                return;
                            samples = samples[start..];
                        }
                        try
                        {
                            splitter.Add(samples);
                        }
                        finally { Elapsed = ResumeMs + splitter.Milliseconds; }
                        if (splitter.Peak > Level)
                            Level = splitter.Peak;
                    }, stop.Token);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
                finally { if (!token.IsCancellationRequested) splitter.Flush(); }
            }
            finally { queue.CompleteAdding(); }
        });
        try
        {
            await Task.Run(async () =>
            {
                foreach (var chunk in queue.GetConsumingEnumerable(token))
                {
                    if (chunk.IsDraft && (Stopped || Paused || queue.Count != 0))
                        continue;
                    Volatile.Write(ref working, 1);
                    Pending = queue.Count + (chunk.IsDraft ? 0 : 1);
                    short[] samples = chunk.Samples;
                    if (chunk.StoredLength != 0)
                    {
                        samples = new short[chunk.StoredLength];
                        using var audio = new FileStream(session.AudioPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        audio.Position = 44 + chunk.FirstSample * sizeof(short);
                        audio.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
                    }
                    long started = Stopwatch.GetTimestamp();
                    var window = (chunk.IsDraft ? history.Snapshot() : history).Prepare(chunk, samples);
                    bool hasSignal = SpeechLevel.Balance(window.Audio, out bool noisy);
                    if (hasSignal && noisy)
                        (chunk.IsDraft ? new VoiceFocus() : focus).Apply(window.Audio);
                    var context = window.Context with
                    {
                        Hints = lexicon.Hints(window.Context)
                    };
                    int scale = hasSignal && SpeechPace.IsRapid(samples) ? 2 : 1;
                    var input = window.Audio;
                    if (scale == 2)
                    {
                        input = DoubleSpeed.Expand(input);
                        context = context with
                        {
                            PrefixSamples = 2 * context.PrefixSamples
                        };
                    }
                    var cues = hasSignal ? await recognize(input, context, translate, token) : new List<Cue>();
                    if (chunk.IsDraft)
                    {
                        token.ThrowIfCancellationRequested();
                        if (Paused || Stopped || cues.Count == 0)
                        {
                            // Never accept two guesses separated by a blank as consecutive.
                            candidate = "";
                            if (shown.Length != 0)
                                Preview?.Invoke("");
                            shown = "";
                        }
                        else
                        {
                            var text = lexicon.Correct(string.Join(" ", cues.Select(c => c.Text))).Trim();
                            string stable = StableWords(candidate, text);
                            candidate = text;
                            if (stable.Length > 0 && stable != shown)
                            {
                                shown = stable;
                                Preview?.Invoke(stable);
                            }
                        }
                        // Leave CPU headroom for capture and prioritize committed audio.
                        long now = Stopwatch.GetTimestamp();
                        Volatile.Write(ref nextPreview, now + (now - started) / 2);
                        Volatile.Write(ref working, 0);
                        continue;
                    }
                    if (file == null)
                    {
                        var cost = Stopwatch.GetElapsedTime(started).TotalMilliseconds * 16 / samples.Length;
                        if (cost > .85)
                            Volatile.Write(ref fastMode, 0);
                        else if (cost < .65)
                            Volatile.Write(ref fastMode, 1);
                    }
                    token.ThrowIfCancellationRequested();
                    int duration = samples.Length / 16, previous = 0;
                    List<Line> lines = new();
                    foreach (var cue in cues)
                    {
                        var text = Regex.Replace(lexicon.Correct(cue.Text), @"\s+", " ").Trim();
                        if (text.Length == 0 || previous >= duration)
                            continue;
                        int start = Math.Clamp(cue.Start / scale, previous, duration - 1);
                        int end = Math.Clamp(cue.End / scale, start + 1, duration);
                        lines.Add(new(chunk.Offset + start, chunk.Offset + end, text));
                        previous = end;
                    }
                    Processed = chunk.Offset + duration;
                    history.Commit(lines);
                    if (lines.Count > 0)
                        append(lines);
                    candidate = shown = "";
                    Preview?.Invoke("");
                    Volatile.Write(ref working, 0);
                    Pending = queue.Count;
                }
            });
        }
        catch
        {
            Abort();
            try
            {
                await producer;
            }
            catch (Exception) { /* Keep the recognition failure. */ }
            throw;
        }
        await producer;
        if (file != null && !Stopped)
            Processed = Elapsed;
    }
}
