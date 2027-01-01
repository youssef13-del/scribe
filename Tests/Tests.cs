using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Scribe;

internal static class Tests
{
    public static int Run(string dest)
    {
        Directory.CreateDirectory(dest);
        using var log = new StreamWriter(Path.Combine(dest, "tests.log")) { AutoFlush = true };
        void Check(bool condition, string msg)
        {
            if (!condition)
                throw new Exception(msg);
            log.WriteLine("PASS " + msg);
        }
        try
        {
            var root = Path.Combine(dest, Guid.NewGuid().ToString("N"));
            PipelineChecks.Run(Check);
            UpgradeChecks.Run(dest,Check);
            StudioChecks.Run(Check);
            StorageChecks.Run(root, Check);
            LibraryTrash.Check(root,Check);
            var stressRoot = root + "-stress";
            var stress = new Session { Folder = Path.Combine(stressRoot, Guid.NewGuid().ToString("N")) };
            Library.Save(stress);
            var phrases = Enumerable.Range(0, 28800).Select(i => new Line(i * 1000, i * 1000 + 950, "Saved speech " + i)).ToList();
            foreach (var group in phrases.Chunk(500))
            {
                stress.Lines.AddRange(group);
                Library.Append(stress, group.ToList());
            }
            File.AppendAllText(Path.Combine(stress.Folder, "speech.jsonl"), "{broken");
            var replay = Library.Load(stressRoot, out _).Single();
            Check(replay.Lines.SequenceEqual(phrases) && !replay.Complete, "eight hours of synthetic timestamps recovered after interrupted journal write");
            Library.Save(replay);
            Check(Library.Load(stressRoot, out _).Single().Lines.Count == 28800, "checkpoint reload without duplicates");
            if (Engine.Ready || File.Exists(Path.Combine(dest, "test-speech.wav")) || File.Exists(Path.Combine(dest, "require-engine")))
            {
                Engine.VerifyAsync("auto", default).GetAwaiter().GetResult();
                Check(true, "bundled offline model integrity");
                var probe = Enumerable.Range(0, 32000).Select(i => (short)(1000 * Math.Sin(i * Math.PI * 440 / 16000))).ToArray();
                using var live = new Engine.Live();
                for (int i = 0; i < 2; i++)
                    live.RecognizeAsync(probe, i == 0 ? default : new SpeechContext("Scribe", "Scribe", 0), false, default).GetAwaiter().GetResult();
                Check(true, "local model inference");
                using (var forced = new Engine.Live { Language = "fr" })
                {
                    forced.RecognizeAsync(probe,default,false,default).GetAwaiter().GetResult();
                    Check(forced.Language == "fr","manual language prompt reaches worker");
                }
                using (var translator = new TranslationWorker("en"))
                {
                    string result = translator.ConvertAsync("Bonjour, où est la gare ?",default).GetAwaiter().GetResult();
                    Check(result.Contains("station",StringComparison.OrdinalIgnoreCase),"offline translation worker French to English");
                    var arabic = translator.ConvertAsync("\u0623\u064a\u0646 \u0645\u062d\u0637\u0629 \u0627\u0644\u0642\u0637\u0627\u0631\u061f",default).GetAwaiter().GetResult();
                    Check(arabic.Contains("station",StringComparison.OrdinalIgnoreCase) || arabic.Contains("train",StringComparison.OrdinalIgnoreCase),"offline Arabic to English");
                    Check(translator.ConvertAsync("2026 - 42%",default).GetAwaiter().GetResult()=="2026 - 42%","translation preserves standalone numbers and punctuation");
                }
                using (var translator = new TranslationWorker("ar"))
                {
                    var result = translator.ConvertAsync("Where is the nearest train station?",default).GetAwaiter().GetResult();
                    Check(result.EnumerateRunes().Any(r => r.Value is >= 0x0600 and <= 0x06FF),"offline English to Arabic");
                }
                var sample = Path.Combine(dest, "test-speech.wav");
                if (File.Exists(sample))
                {
                    using var speech = new Recording();
                    var transcript = new Session { Language = "auto" };
                    speech.Run(transcript, sample, false, false, transcript.Lines.AddRange,
                        (emit, ct) => Audio.Decode(sample, emit, ct), live.RecognizeAsync).GetAwaiter().GetResult();
                    Check(transcript.Lines.Count > 0, "offline speech recognition through media import");
                    File.WriteAllText(Path.Combine(dest, "test-speech.txt"), transcript.Export("txt"));
                    var data = new List<short>();
                    Audio.Decode(sample, x => data.AddRange(x), default);
                    var timer = Stopwatch.StartNew();
                    var previews = new List<string>();
                    long firstFinal = -1;
                    var finished = new List<Line>();
                    using var paced = new Recording
                    {
                        Preview = text =>
                        {
                            if (text.Length > 0)
                                previews.Add($"{timer.ElapsedMilliseconds} ms {text}");
                        }
                    };
                    paced.Run(new Session(), null, false, false, lines =>
                    {
                        if (firstFinal < 0)
                            firstFinal = timer.ElapsedMilliseconds;
                        finished.AddRange(lines);
                    }, (emit, ct) =>
                    {
                        int sent = 0;
                        foreach (var packet in data.Chunk(320))
                        {
                            sent += packet.Length;
                            int wait = sent / 16 - (int)timer.ElapsedMilliseconds;
                            if (wait > 0)
                                Thread.Sleep(wait);
                            emit(packet);
                        }
                    }, live.RecognizeAsync).GetAwaiter().GetResult();
                    File.WriteAllLines(Path.Combine(dest, "drafts.log"), previews.Append("First final " + firstFinal)
                        .Concat(finished.Select(l => l.Text)));
                    Check(finished.Count > 0 && previews.Count > 0 && paced.Processed <= paced.Elapsed,
                        "real-time replay produced drafts and saved phrases");
                }
            }

            Check(Recording.StableWords("Hello there", "hello there, friend") == "hello there," &&
                Recording.StableWords("Yeah.", "One") == "" &&
                Recording.StableWords("\u4f60\u597d", "\u4f60\u597d\u554a") == "\u4f60\u597d",
                "preview suppresses changing guesses and handles unspaced text");
            var liveChunks = new List<Chunk>();
            var splitLive = new Splitter(false, liveChunks.Add, canPreview: () => true);
            var original = Signal(48000);
            splitLive.Add(original);
            splitLive.Flush();
            Check(liveChunks.Count(c => c.IsDraft) > 1 &&
                liveChunks.Single(c => !c.IsDraft).Samples.SequenceEqual(original),
                "multiple drafts leave every final sample untouched");
            var partials = new List<string>();
            using var frames = new MemoryStream();
            foreach (var piece in new[] { "Bon", "Bonjour", "Bonjour !" })
            {
                var bytes = Encoding.UTF8.GetBytes(piece);
                frames.Write(BitConverter.GetBytes(piece.EndsWith("!") ? bytes.Length : -bytes.Length));
                frames.Write(bytes);
            }
            frames.Position = 0;
            var final = Engine.ReadFrames(frames, partials.Add, 2000, default).GetAwaiter().GetResult();
            Check(partials.SequenceEqual(new[] { "Bon", "Bonjour", "" }) && final.Single().Text == "Bonjour !", "preview superseded by one final phrase");
            static short[] Signal(int count, double hz = 440, double gain = 1000) =>
                Enumerable.Range(0, count).Select(i => (short)(gain * Math.Sin(i * Math.PI * hz / 8000))).ToArray();
            var mixer = new StereoMix();
            Check(Enumerable.Range(0, 3000).Select(i => mixer.Mix(.7f, -.7f)).ToArray()[^1] > .65f &&
                Math.Abs(new StereoMix().Mix(.1f, .5f) - .3f) < .001f, "reversed stereo polarity does not erase live speech");
            var faint = Signal(16000, 440, 16);
            Check(SpeechLevel.Balance(faint, out _) && faint.Max() > 100, "automatic gain for soft speech");
            var loud = Signal(16000, 440, 30000);
            var keep = loud.ToArray();
            Check(SpeechLevel.Balance(loud, out _) && loud.SequenceEqual(keep), "strong audio left intact");
            var hiss = new Random(39);
            Check(!SpeechLevel.Balance(Enumerable.Range(0, 16000).Select(_ => (short)hiss.Next(-400, 401)).ToArray(), out _),
                "stationary hiss bypasses inference");
            var expanded = DoubleSpeed.Expand(Signal(16000));
            int crossings = Enumerable.Range(1, expanded.Length - 1).Count(i => expanded[i - 1] <= 0 && expanded[i] > 0);
            Check(expanded.Length == 32000 && Math.Abs(crossings - 880) < 15, "2x audio duration and pitch preservation");
            static short[] Rhythm(int period) => Signal(32000).Select((x, i) =>
                (short)(x * (.08 + .92 * Math.Pow(Math.Sin(Math.PI * i / period), 2)))).ToArray();
            Check(!SpeechPace.IsRapid(Rhythm(3200)) && !SpeechPace.IsRapid(Signal(32000)) &&
                !SpeechPace.IsRapid(new short[32000]), "normal pace, steady tone and silence stay unchanged");
            Check(SpeechPace.IsRapid(Rhythm(1600)) && !SpeechPace.IsRapid(Rhythm(3200)),
                "rapid cadence detected and cleared on next phrase");
            var timestamps = new List<Line>();
            using var dual = new Recording();
            dual.Run(new Session(), "video", false, false, timestamps.AddRange,
                (emit, ct) => emit(Rhythm(1600)), (audio, ctx, tr, ct) =>
                {
                    if (audio.Length != 64000)
                        throw new Exception("Wrong speed");
                    return Task.FromResult(new List<Cue> { new(0, 2000, "Test"), new(2000, 4000, "speech") });
                }).GetAwaiter().GetResult();
            Check(dual.Elapsed == 2000 && timestamps[1].Start == 1000 && timestamps[1].End == 2000, "2x subtitles stay on source clock");
            var history = new PhraseHistory();
            var first = history.Prepare(new Chunk(0, []) { EndsInSpeech = true }, Signal(25600));
            history.Commit([new Line(0, 1600, "Take the train to London")]);
            var next = history.Prepare(new Chunk(1600, []) { FirstSample = 25600, EndsInSpeech = true }, Signal(25600));
            Check(next.Audio.Length == 30720 && first.Audio[^5120..].SequenceEqual(next.Audio[..5120]), "320 ms continuous audio overlap");
            Check(next.Context.Hints == "" && next.Context.Reconcile("London is busy") == "London is busy", "no inferred hotwords or single-word deletions");
            Check(next.Context.Reconcile("to London tomorrow") == "tomorrow" && next.Context.Reconcile("London") == "London" &&
                new SpeechContext("no", "", 5120).Reconcile("no more") == "no more", "multiword overlap and deliberate repeats");
            var afterPause = history.Prepare(new Chunk(3200, []) { FirstSample = 51200, Epoch = 1 }, Signal(16000));
            Check(afterPause.Context.PrefixSamples == 0 && afterPause.Context.Hints == "", "pause clears earlier speech and text");
            var gap = history.Prepare(new Chunk(6000, []) { FirstSample = 96000, Epoch = 1 }, Signal(16000));
            Check(gap.Audio.Length == 16000 && gap.Context.Prior == "", "silence resets continuity");
            static double LevelOf(double hz)
            {
                var filter = new RumbleFilter();
                return Math.Sqrt(Signal(16000, hz).Select(x => (double)filter.Next(x)).Skip(1000).Average(x => x * x));
            }
            Check(LevelOf(20) < 250 && LevelOf(440) > 650, "rumble attenuation and speech-band preservation");
            var dc = new Splitter(false, _ => throw new Exception("DC offset counted as speech"));
            dc.Add(Enumerable.Repeat((short)950, 48000).ToArray());
            dc.Flush();
            Check(dc.Milliseconds == 3000, "constant input rejected");
            using var boundary = new Recording { Options = new(Quick: true) };
            var joined = new List<Line>();
            int requests = 0;
            boundary.Run(new Session(), null, false, false, joined.AddRange, (emit, ct) => emit(Signal(51200)),
                (pcm, context, translate, ct) =>
                {
                    bool firstCall = requests++ == 0;
                    if (!firstCall && (pcm.Length != 30720 || context.Hints != ""))
                        throw new Exception("Missing phrase history");
                    var text = firstCall ? "We went to London" : "to London yesterday";
                    return Task.FromResult(Engine.Parse(context.Reconcile(text), (pcm.Length - context.PrefixSamples) / 16));
                }).GetAwaiter().GetResult();
            Check(requests == 2 && joined.Count == 2 && joined[0].End == 1600 && joined[1].Start == 1600 &&
                joined[1].End == 3200 && joined[1].Text == "yesterday", "overlap adds no time or repeated words to saved lines");
            using var drafts = new MemoryStream();
            foreach (var piece in new[] { "to London tom", "to London tomorrow." })
            {
                var bytes = Encoding.UTF8.GetBytes(piece);
                drafts.Write(BitConverter.GetBytes(piece.EndsWith(".") ? bytes.Length : -bytes.Length));
                drafts.Write(bytes);
            }
            drafts.Position = 0;
            partials.Clear();
            var merged = Engine.ReadFrames(drafts, partials.Add, 1600, default, next.Context).GetAwaiter().GetResult();
            Check(partials.SequenceEqual(new[] { "tom", "" }) && merged.Single().Text == "tomorrow.", "preview and final text use the same boundary");
            var chunks25 = new List<Chunk>();
            var precise = new Splitter(false, chunks25.Add);
            precise.Add(Signal(25600));
            Check(chunks25.Count == 0, "accuracy mode avoids forced 1.6 second cuts");
            precise.Add(Signal(40000));
            precise.Add(Signal(1280, 440, 50));
            precise.Add(Signal(30000));
            precise.Flush();
            Check(chunks25.Count == 2 && chunks25[0].Samples.Length is >= 65600 and <= 66880 &&
                chunks25[1].FirstSample == chunks25[0].Samples.Length && chunks25.Sum(x => x.Samples.Length) == 96880, "quiet boundary preserves all audio and timing");
            var soft = new List<Chunk>();
            var quietWords = new Splitter(false, soft.Add);
            quietWords.Add(Signal(8000, 440, 45));
            quietWords.Flush();
            Check(soft.Single().Samples.Length == 8000, "low-level words retained");
            var fileSilence = new List<Chunk>();
            var imported = new Splitter(true, fileSilence.Add);
            imported.Add(Signal(18000));
            imported.Add(new short[160000]);
            imported.Flush();
            Check(fileSilence.Count == 1 && fileSilence[0].Samples.Length <= 28000, "imports exclude long trailing silence");
            var limits = new List<int>();
            bool busy = false;
            var fast = new Splitter(false, c => limits.Add(c.Samples.Length), () => busy, quick: true);
            fast.Add(Signal(38400));
            busy = true;
            fast.Add(Signal(64000));
            Check(limits.SequenceEqual(new[] { 38400, 64000 }), "adaptive live segment duration");
            var quick = new Splitter(false, c => limits.Add(c.Samples.Length), () => false, () => true, quick: true);
            quick.Add(Signal(25600));
            Check(limits.Last() == 25600, "first continuous phrase dispatched at 1.6 seconds");
            var s = new Session { Folder = Path.Combine(root, Guid.NewGuid().ToString("N")), Title = "Interview notes", Source = "Computer audio" };
            Library.Save(s);
            short[] tone = Enumerable.Range(0, 16000 * 3 / 2).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 16000))).ToArray();
            using var job = new Recording();
            job.Run(s, null, false, true, lines => s.Lines.AddRange(lines), (emit, ct) =>
            {
                emit(new short[16000]);
                emit(tone);
                emit(new short[16000]);
                emit(tone);
            }, (audio, lang, trans, ct) => Task.FromResult(new List<Cue> { new(0, audio.Length / 16, "Bonjour à tous. مرحبا") })).GetAwaiter().GetResult();
            s.Duration = job.Elapsed;
            Check(job.Elapsed == 5000 && s.Lines.Count == 2 && s.Lines[1].Start >= s.Lines[0].End, "segment split and final flush");
            using var pause = new Recording();
            var chunks = 0;
            pause.Run(s, null, true, false, _ => { }, (emit, ct) =>
            {
                emit(tone);
                pause.Paused = true;
                emit(tone);
                pause.Paused = false;
                emit(tone);
                pause.Stop();
                ct.ThrowIfCancellationRequested();
            }, (_, _, _, _) => { chunks++; return Task.FromResult(new List<Cue>()); }).GetAwaiter().GetResult();
            Check(chunks == 2 && pause.Elapsed == 3000, "pause excludes audio and stop drains queued speech");
            var quiet = new Splitter(false, _ => throw new Exception("Silence sent to engine"));
            quiet.Add(new short[16000 * 60]);
            quiet.Flush();
            Check(quiet.Milliseconds == 60000, "silence suppression preserves timing");
            int continuous = 0;
            var longTake = new Splitter(false, chunk =>
            {
                if (chunk.Samples.Length > 80000)
                    throw new Exception("chunk exceeds 5s");
                continuous += chunk.Samples.Length;
            });
            for (int i = 0; i < 80; i++)
                longTake.Add(tone);
            longTake.Flush();
            Check(continuous == 16000 * 120, "continuous input stays bounded with no sample gaps");
            int decoded = 0;
            Task.Run(() => Audio.Decode(s.AudioPath, a => decoded += a.Length, default)).GetAwaiter().GetResult();
            Check(Math.Abs(decoded - 80000) < 500, "WAV recording round trip");
            Check(Engine.Parse("\nBonjour le monde.\r\n", 1000).Single() == new Cue(0, 1000, "Bonjour le monde."), "local result timing and whitespace");
            using var failed = new Recording();
            try
            {
                failed.Run(s, "source", false, false, _ => { }, (emit, ct) =>
                {
                    for (int i = 0; i < 200; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        emit(tone);
                    }
                }, (_, _, _, _) => throw new InvalidDataException("broken inference")).GetAwaiter().GetResult();
                throw new Exception("failed to signal worker error");
            }
            catch (InvalidDataException) { Check(failed.Stopped, "worker failure cancels blocked producer"); }
            using var cancelling = new Recording();
            var abortTask = cancelling.Run(s, null, false, false, _ => { }, (emit, ct) =>
            {
                emit(tone);
                emit(new short[16000]);
                ct.WaitHandle.WaitOne();
                ct.ThrowIfCancellationRequested();
            }, async (_, _, _, ct) => { await Task.Delay(Timeout.Infinite, ct); return []; });
            cancelling.Abort();
            try
            {
                abortTask.WaitAsync(TimeSpan.FromSeconds(4)).GetAwaiter().GetResult();
                throw new Exception("Abort ignored");
            }
            catch (OperationCanceledException) { Check(cancelling.Stopped, "abort releases capture and recognition"); }
            try
            {
                Engine.Parse("[ERROR] invalid", 1000);
                throw new Exception("Bad response accepted");
            }
            catch (InvalidDataException) { Check(true, "invalid inference rejected"); }
            s.Lines[0] = s.Lines[0] with
            {
                Star = true,
                Speaker = "Sam"
            };
            s.Notes = "Takeaways";
            s.Complete = true;
            Check(s.Export("srt").Contains(" --> ") && s.Export("vtt").StartsWith("WEBVTT") && s.Export("md").Contains(s.Notes) && s.Export("txt").Contains("مرحبا"), "subtitle, text and notes formats");
            Library.Save(s);
            Library.Save(s);
            File.WriteAllText(Path.Combine(s.Folder, "session.json"), "{broken");
            var recovered = Library.Load(root, out int count).Single();
            Check(count == 1 && !recovered.Complete && recovered.Lines.First().Star, "backup recovery");
            Library.Save(recovered);
            Check(JsonSerializer.Deserialize<Session>(File.ReadAllText(Path.Combine(s.Folder, "session.bak")))?.Lines.Count == 2, "saving a recovery preserves the working backup");
            Library.Save(s);
            var app = new Application();
            var lex = new Lexicon("Jandouba\nsea bird => Seabird\nfrançais");
            Check(lex.Correct("sea bird, jandouba, FRANÇAIS") == "Seabird, Jandouba, français" && lex.Correct("Jandoubas") == "Jandoubas", "multilingual vocabulary, corrections and word boundaries");
            Check(Encoding.UTF8.GetByteCount(lex.Hints(new SpeechContext("", "", 0))) <= 256, "bounded vocabulary");
            var mix = Signal(32000, 220, 2000);
            var focused = (short[])mix.Clone();
            new VoiceFocus().Apply(focused);
            Check(focused.Skip(24000).Sum(v => Math.Abs((double)v)) < .8 * mix.Skip(24000).Sum(v => Math.Abs((double)v)) && focused.Max() > 0, "background attenuation");
            using var resumed = new Recording { ResumeMs = 1500, Options = new("hello => Hello") };
            var resumedLines = new List<Line>();
            resumed.Run(new Session(), "file", false, false, resumedLines.AddRange, (emit, ct) => { emit(tone); emit(tone); },
                (x, ctx, tr, ct) => Task.FromResult(new List<Cue> { new(0, x.Length / 16, "hello") })).GetAwaiter().GetResult();
            Check(resumedLines.Count == 1 && resumedLines[0] == new Line(1500, 3000, "Hello") && resumed.Processed == 3000, "resume skips recognized audio and preserves timestamps");
            ImportSource.Store(s, s.AudioPath);
            Check(ImportSource.Resolve(s) == s.AudioPath, "resume source validation");
            ImportSource.Forget(s);
            s.Favorite = true;
            s.Collection = "Interviews";
            s.Tags = "first, sample";
            s.Lines[0] = s.Lines[0] with
            {
                Highlight = true,
                Annotation = "Review this line"
            };
            Library.Save(s);
            var archive = Path.Combine(dest, Guid.NewGuid().ToString("N") + ".scribe");
            var key = Guid.NewGuid().ToString();
            var restoreRoot = Path.Combine(dest, Guid.NewGuid().ToString("N"));
            LibraryArchive.Write(s, archive, key);
            var restored = LibraryArchive.Read(restoreRoot, archive, key);
            Check(restored.Favorite && restored.Lines.SequenceEqual(s.Lines) && restored.Collection == s.Collection && File.ReadAllBytes(restored.AudioPath).SequenceEqual(File.ReadAllBytes(s.AudioPath)), "protected archive with audio, annotations and metadata");
            try
            {
                LibraryArchive.Read(restoreRoot, archive, key + "x");
                throw new Exception("Wrong password accepted");
            }
            catch (System.Security.Cryptography.CryptographicException) { Check(true, "wrong archive password rejected"); }
            var word = Path.Combine(dest, "sample.docx");
            EditorDocuments.Write(word, "docx", s);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(word))
                Check(zip.GetEntry("word/document.xml") != null, "Word export");
            var pdf = Path.Combine(dest, "sample.pdf");
            EditorDocuments.Write(pdf, "pdf", s);
            Check(File.ReadAllBytes(pdf).AsSpan().StartsWith("%PDF-"u8), "PDF export");
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            var win = new MainWindow(root);
            void Render(string filename, int width, int height, Window? target = null)
            {
                var content = (FrameworkElement)(target ?? win).Content;
                content.Measure(new Size(width, height));
                content.Arrange(new Rect(0, 0, width, height));
                content.UpdateLayout();
                var bmp = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(content);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bmp));
                using var file = File.Create(Path.Combine(dest, filename + ".png"));
                png.Save(file);
                Check(file.Length > 12000, "render " + filename);
            }
            Check(win.Resources["Paper"].ToString()=="#FF000000" && win.Resources["Stage"].ToString()=="#FF000000" && win.ArcadeSky.Mode==9,"black studio defaults");
            Render("studio", 1164, 761);
            Render("compact", 1004, 650);
            Check(win.FileAction.ActualWidth>100 && win.Record.ActualWidth>=140,"compact studio controls fit");
            if (Engine.Ready)
                Check(win.FileAction.Visibility == Visibility.Visible, "direct audio and video import action");
            win.History.IsEnabled=false;
            Render("recording-sidebar",1004,650);
            Check(System.Windows.Media.VisualTreeHelper.GetChild(win.History,0) is System.Windows.Controls.Border disabledRail &&
                Equals(disabledRail.Background,win.Resources["Rail"]),"disabled history retains sidebar color");
            win.History.IsEnabled=true;
            var modelPreview=win.ModelPreview();
            Render("models",540,540,modelPreview);
            modelPreview.Close();
            var mini = new MainWindow.CaptionSurface(win);
            mini.SetCompact();
            Render("mini",580,184,mini);
            Check(mini.IsMini && mini.MiniArtworkVisibility==Visibility.Visible,"mini recorder retains artwork");
            mini.Close();
            var gallery = win.ArtworkGallery();
            var artList = ((System.Windows.Controls.DockPanel)gallery.Content).Children.OfType<System.Windows.Controls.ListBox>().Single();
            Check(artList.Items.Count == 11 && ArtCatalog.Normalize("unknown") == "angel" && ArtCatalog.Normalize("cathedral") == "kitsune" && !ArtCatalog.Items.Any(x=>x.Id=="cathedral"),"gallery contains 11 artworks and migrates retired cathedral selection");
            Render("gallery", 840, 650, gallery);
            for (int i=0;i<ArtCatalog.Items.Length;i++)
            {
                artList.SelectedIndex=i;
                Check((string)win.Resources["SelectedArtwork"] == ArtCatalog.Items[i].Id,
                    "artwork selection "+ArtCatalog.Items[i].Id);
            }
            artList.SelectedIndex=1;
            Render("moth", 1164, 761);
            artList.SelectedIndex=4;
            Render("kitsune",1164,761);
            artList.SelectedIndex=5;
            Render("rose",1164,761);
            gallery.Close();
            Check((string)win.Resources["SelectedArtwork"] == "angel","cancel restores artwork selection");
            var motionArt = new AngelArt { Artwork="eye" };
            motionArt.Pose(4.625,0);
            Check(motionArt.BlinkIndex==6,"eye closes on blink");
            motionArt.Pose(5.05,0);
            Check(motionArt.BlinkIndex==0,"eye opens after blink");
            motionArt.Artwork="moth";motionArt.Pose(.5,0);
            Check(motionArt.WingFold<.98 && Math.Abs(motionArt.LeftAngle)>1,"moth wing flapping and fold");
            motionArt.Artwork="koi";motionArt.Pose(3,0);
            Check(motionArt.SwimAngle>5,"koi swim around center");
            motionArt.Artwork="jelly";motionArt.Pose(.7,0);
            Check(motionArt.BellScale<.98,"jellyfish bell contraction");
            motionArt.Artwork="rose";motionArt.Pose(.9,0);
            Check(Math.Abs(motionArt.SwimAngle)>1,"rose sways");
            motionArt.Motion=new AngelMotion(Enabled:false);
            motionArt.Pose(3,0);
            Check(motionArt.SwimAngle==0 && motionArt.BellScale==1,"subject motion respects disable");
            var animation = win.AnimationEditor();
            var motionPanel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)animation.Content).Content;
            var angel = (AngelArt)motionPanel.Children.OfType<System.Windows.Controls.Border>().First().Child;
            Render("animation", 402, 650, animation);
            angel.Pose(.8,0);
            Check(Math.Abs(angel.LeftAngle)>1 && angel.LeftAngle == -angel.RightAngle && 
                Math.Abs(angel.LiftOffset)>1 && Math.Abs(angel.HairAngle)>1 && angel.HaloScale>1 &&
                angel.ParticlesVisible, "independent wing, float, hair, halo and particle motion");
            var idleAngle = angel.LeftAngle;
            for (int i = 0; i < 25; i++) angel.Pose(.8,1);
            Check(angel.LeftAngle>idleAngle+3, "audio envelope increases wing motion");
            angel.Motion = new AngelMotion(Wings:false,Floating:false,Hair:false,Halo:false,Particles:false,Audio:false,Shimmer:false);
            angel.Pose(.8,1);
            Check(angel.LeftAngle==0 && angel.LiftOffset==0 && angel.HairAngle==0 && angel.HaloScale==1 &&
                !angel.ParticlesVisible, "individual motion switches");
            angel.Motion = new AngelMotion(Enabled:false);
            angel.Pose(.8,1);
            Check(!angel.Running && angel.LeftAngle==0 && angel.LiftOffset==0, "disabled animation is static");
            var originalMotion = win.Resources["AngelMotion"];
            var speed = motionPanel.Children.OfType<System.Windows.Controls.Slider>().First();
            speed.Value=1.5;
            Check(((AngelMotion)win.Resources["AngelMotion"]).Speed==1.5, "live animation speed setting");
            animation.Close();
            Check(Equals(win.Resources["AngelMotion"], originalMotion), "cancel restores animation settings");
            var editor = win.ColorEditor();
            var panel = (System.Windows.Controls.StackPanel)((System.Windows.Controls.ScrollViewer)editor.Content).Content;
            var combos = panel.Children.OfType<System.Windows.Controls.ComboBox>().ToArray();
            var before = win.Resources["AngelInk"].ToString();
            combos[0].SelectedIndex = 2;
            Check(win.Resources["AngelInk"].ToString() != before, "palette preview changes artwork");
            combos[1].SelectedIndex = 3;
            var hex = panel.Children.OfType<System.Windows.Controls.DockPanel>().First().Children.OfType<System.Windows.Controls.TextBox>().Single();
            hex.Text = "#FFFEDD";
            Check(win.Resources["AngelInk"].ToString() == "#FFFFFEDD", "custom artwork color");
            Render("colors", 392, 552, editor);
            Render("ice", 1164, 761);
            editor.Close();
            Check(win.Resources["AngelInk"].ToString() == before, "cancel restores palette");
            var browser = new LibraryBrowser(win, [s, new Session { Title = "Draft" }], s, true);
            Render("library", 930, 580, browser);
            browser.Kind.SelectedIndex = 1;
            Check(browser.Results.Items.Count == 1 && browser.Selected == s, "favorite library filter");
            browser.Query.Text = "no matches here";
            browser.Refresh();
            Check(!browser.OpenSession.IsEnabled && browser.NoResults.Visibility == Visibility.Visible, "empty library search");
            browser.Query.Text = "review this line";
            browser.Refresh();
            Check(browser.Selected == s, "library annotation search");
            browser.SelectMode.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            browser.Results.SelectAll();
            Check(browser.Results.SelectedItems.Count == 1 && browser.Transfer.IsEnabled, "select only visible matches");
            browser.Query.Clear();
            browser.Kind.SelectedIndex = 0;
            browser.Refresh();
            browser.Results.SelectAll();
            Check(browser.Results.SelectedItems.Count == 2 && !browser.OpenSession.IsEnabled, "multi-session selection");
            Render("bulk", 930, 580, browser);
            browser.ShowSessions([s, new Session { Title = "Second" }]);
            Check(browser.Selected == null && !browser.Purge.IsEnabled && !browser.Transfer.IsEnabled,
                "Trash never preselects a session");
            browser.SelectMode.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            browser.Results.SelectAll();
            Render("trash", 760, 450, browser);
            Check(browser.Purge.IsEnabled && browser.Purge.ActualWidth >= 100 && browser.Transfer.IsEnabled,
                "compact Trash offers both restore and permanent delete");
            browser.Query.Text = "Second";
            browser.Refresh();
            Check(!browser.Purge.IsEnabled && browser.Selected == null, "filter clears destructive selection");
            browser.ShowSessions(null);
            Check(browser.Purge.Visibility == Visibility.Collapsed && browser.OpenSession.IsEnabled, "return to library");
            browser.Close();
            win.TitleBox.Text = "  Weekly notes  ";
            Check(win.DraftTitle(null) == "Weekly notes" && win.DraftTitle("sample.wav") == "Weekly notes", "custom session name before capture and import");
            win.TitleBox.Clear();
            Check(win.DraftTitle("sample.wav") == "sample", "default import name");
            Check(win.Spoken.Items.Count == 15 && win.Spoken.SelectedIndex == 0 && win.Target.Items.Count == 100, "language menus");
            win.Spoken.SelectedValue = "fr";
            win.TranslationOn.IsChecked = true;
            win.Target.SelectedValue = "ar";
            Render("languages", 1004, 650);
            var bilingual = new Session { Translate = true, TargetLanguage = "es", Lines = [new Line(10,1200,"Hello")] };
            bilingual.Translations[0] = new("Hello","Hola");
            win.LoadSession(bilingual);
            Check(bilingual.Lines[0].Rendering.Text == "Hola" && MainWindow.TranslatedCopy(bilingual).Export("srt").Contains("Hola")
                && bilingual.Export("txt").Trim() == "Hello", "translation preserves original text and timing");
            Check(MainWindow.TranslatedCopy(bilingual,true).Export("srt").Contains("Hello\nHola") &&
                MainWindow.TranslatedCopy(bilingual,true).Lines[0].Start == 10,"bilingual export preserves timestamps and source");
            Check(LibraryBrowser.Matches(bilingual,"Hola"),"translation searchable in library");
            var rtl = new Line(0,1000,"Test");
            rtl.Rendering.Update("\u0645\u0631\u062d\u0628\u0627");
            Check(rtl.Rendering.Direction == FlowDirection.RightToLeft,"right-to-left translation layout");
            Check(Translator.IsSentenceEnd("\u061F") && Translator.IsSentenceEnd("\u3002") &&
                Session.Clock(90000000) == "25:00:00","multilingual punctuation and long subtitle timestamps");
            win.LoadSession(s);
            win.Lines.SelectedIndex = 1;
            Check(win.PhrasePlay.IsEnabled && win.Timeline.Value == s.Lines[1].Start &&
                win.Timeline.SelectionEnd == s.Lines[1].End, "phrase selection links audio range");
            Render("editor", 1004, 671);
            win.Find.Text = "missing phrase";
            Check(win.ResetFilter.Visibility == Visibility.Visible && win.Lines.Items.Count == 0, "filter recovery available");
            win.ResetFilter.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(win.Lines.Items.Count == 2 && win.Find.Text == "", "clear filters restores transcript");
            win.Find.Text = "bonjour";
            Check(win.Lines.Items.Count == 2, "search");
            win.Stars.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Check(win.Lines.Items.Count == 1, "star filter");
            win.CheckRevisions(Path.Combine(root,Guid.NewGuid().ToString("N")),Check);
            win.Close();
            log.WriteLine("OK " + typeof(Window).Assembly.Location);
            return 0;
        }
        catch (Exception e) { log.WriteLine(e.ToString()); return 1; }
    }
}
