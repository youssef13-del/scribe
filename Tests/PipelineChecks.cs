namespace Scribe;

internal static class PipelineChecks
{
    public static void Run(Action<bool, string> check)
    {
        var random = new Random(547);
        var audio = Enumerable.Range(0, 160000).Select(_ => (short)random.Next(-160, 161)).ToArray();
        // This 200 ms answer occupies just 2% of a ten-second window.
        for (int i = 64000; i < 67200; i++)
            audio[i] += (short)(1000 * Math.Sin(2 * Math.PI * 180 * i / 16000));
        check(SpeechLevel.Balance(audio, out _), "short speech burst survives a stationary noise floor");

        var question = new SpeechContext("are you\u061f", "", 5120);
        check(question.Reconcile("are you there") == "are you there",
            "intentional repetition after a question survives overlap removal");
        check(Recording.StableWords("... today", "! tomorrow") == "",
            "unrelated punctuation cannot form a stable draft");

        var history = new PhraseHistory();
        history.Prepare(new Chunk(0, []) { EndsInSpeech = true }, audio[..8000]);
        history.Commit([new Line(0, 500, "earlier speech")]);
        var next = new Chunk(500, []) { FirstSample = 8000 };
        var preview = history.Snapshot().Prepare(next, audio[8000..16000]);
        var final = history.Prepare(next, audio[8000..16000]);
        check(preview.Context == final.Context && preview.Audio.SequenceEqual(final.Audio),
            "draft processing preserves final filter history and time alignment");

        using var invalid = new MemoryStream(BitConverter.GetBytes(int.MinValue));
        try
        {
            Engine.ReadFrames(invalid, null, 500, default).GetAwaiter().GetResult();
            throw new InvalidOperationException("Oversized worker frame accepted.");
        }
        catch (InvalidDataException)
        {
            check(true, "oversized worker frame rejected before allocation");
        }
    }
}
