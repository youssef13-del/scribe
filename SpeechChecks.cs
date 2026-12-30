namespace Scribe;

// Developer benchmark. Uses only a local fixture, never a saved session.
static class SpeechChecks
{
    public static int Run(string folder)
    {
        if (!File.Exists(Path.Combine(folder, "test-speech.wav")))
            return 2;
        using var log = new StreamWriter(Path.Combine(folder, "conditions.log")) { AutoFlush = true };
        try
        {
            Engine.VerifyAsync("auto", default).GetAwaiter().GetResult();
            using var live = new Engine.Live();
            var data = new List<short>();
            Audio.Decode(Path.Combine(folder, "test-speech.wav"), x => data.AddRange(x), default);
            short[] clean = data.ToArray();
            void Test(string label, short[] audio)
            {
                var t = Stopwatch.StartNew();
                using var r = new Recording();
                var saved = new List<Line>();
                r.Run(new Session(), "fixture", false, false, saved.AddRange, (emit, ct) => emit(audio), live.RecognizeAsync).GetAwaiter().GetResult();
                log.WriteLine($"{label} {t.ElapsedMilliseconds}/{audio.Length / 16}ms {string.Join(" ", saved.Select(l => l.Text))}");
                if (saved.Any(l => l.Start < 0 || l.End > r.Elapsed || l.Start >= l.End))
                    throw new Exception("Invalid clock");
            }
            short[] Mix(Func<int, double> f) => Enumerable.Range(0, clean.Length)
                .Select(i => (short)Math.Clamp(Math.Round(f(i)), -32768, 32767)).ToArray();
            short[] Rate(double speed) => Enumerable.Range(0, (int)(clean.Length / speed))
                .Select(i => clean[(int)(i * speed)]).ToArray();
            var rnd = new Random(42);
            Test("clean", clean);
            string video = Path.Combine(folder, "sample.avi");
            if (File.Exists(video))
            {
                int ms = 0;
                var track = new List<short>();
                Audio.Decode(video, x => track.AddRange(x), default, x => ms = x);
                log.WriteLine($"video {ms} ms {track.Count} samples");
                // AVI demuxers may shift sample alignment. Verify both ends independently.
                foreach (int at in new[] { 16000, clean.Length - 16000 })
                {
                    double best = 0;
                    for (int shift = -320; shift <= 320; shift++)
                    {
                        double dot = 0, a = 0, b = 0;
                        for (int i = at; i < at + 6400; i += 4)
                        {
                            double l = clean[i], r = track[i + shift];
                            dot += l * r;
                            a += l * l;
                            b += r * r;
                        }
                        best = Math.Max(best, dot / Math.Sqrt(a * b + 1));
                    }
                    log.WriteLine($"track correlation {best:F3}");
                    if (best < .9)
                        throw new Exception("Video speech mismatch");
                }
                if (Math.Abs(track.Count - clean.Length) > 320 || Math.Abs(ms - clean.Length / 16) > 150)
                    throw new Exception("Incomplete video track");
                Test("video", track.ToArray());
            }
            Test("quiet", Mix(i => clean[i] * .025));
            Test("levels", Mix(i => clean[i] * (i < 50000 ? 8 : i < 90000 ? .025 : 1)));
            Test("clipped", Mix(i => clean[i] * 55));
            Test("hum", Mix(i => clean[i] + 1100 * Math.Sin(2 * Math.PI * 60 * i / 16000)));
            Test("wind", Mix(i => clean[i] + 2000 * Math.Sin(2 * Math.PI * 35 * i / 16000)));
            Test("hiss", Mix(i => clean[i] + rnd.Next(-350, 351)));
            Test("echo", Mix(i => clean[i] + (i < 2400 ? 0 : .45 * clean[i - 2400])));
            Test("muffled", Mix(i => Enumerable.Range(0, 8).Sum(k => clean[Math.Max(0, i - k)]) / 8.0));
            Test("dropouts", Mix(i => i % 12960 < 400 ? 0 : clean[i]));
            Test("slow-tempo", DoubleSpeed.Expand(clean));
            Test("fast-tempo", DoubleSpeed.Stretch(clean, 1 / 1.5));
            Test("double-tempo", DoubleSpeed.Stretch(clean, .5));
            Test("slow-pitch", Rate(.75));
            Test("fast-pitch", Rate(1.5));
            Test("double-pitch", Rate(2));
            Test("noise-only", Mix(i => rnd.Next(-160, 161)));
            Test("silence", new short[32000]);
            return 0;
        }
        catch (Exception e) { log.WriteLine(e); return 1; }
    }
}
