namespace Scribe;

// Waveform similarity overlap-add for pitch-preserving expansion of 2x speech.
// Every output hop uses an absolute input target, avoiding cumulative timing drift.
static class DoubleSpeed
{
    const int Hop = 320, Blend = 160, Radius = 112;
    static readonly double[] Fade = Enumerable.Range(0, Blend)
        .Select(i => .5 - .5 * Math.Cos(Math.PI * (i + 1) / (Blend + 1))).ToArray();

    public static short[] Expand(short[] source) => Stretch(source, 2);

    internal static short[] Stretch(short[] source, double factor)
    {
        int n = source.Length;
        var output = new short[checked((int)Math.Round(n * factor))];
        if (n < Hop + Blend || output.Length < Hop + Blend)
        {
            for (int i = 0; i < output.Length; i++)
                output[i] = source[Math.Min(n - 1, (int)(i / factor))];
            return output;
        }
        Array.Copy(source, output, Hop + Blend);
        for (int dest = Hop; dest < output.Length; dest += Hop)
        {
            int len = Math.Min(Hop + Blend, output.Length - dest);
            int expected = Math.Min((int)(dest / factor), n - len);
            int blend = Math.Min(len, Blend);
            int lo = Math.Max(0, expected - Radius), hi = Math.Min(n - len, expected + Radius);
            int best = expected;
            double score = -2;
            // Normalize cross-correlation using the existing overlap as a reference.
            double energy = 1;
            for (int k = 0; k < blend; k += 2)
                energy += (double)output[dest + k] * output[dest + k];
            if (energy > blend * 16)
            {
                for (int j = lo; j <= hi; j++)
                {
                    double dot = 0, power = 1;
                    for (int k = 0; k < blend; k += 2)
                    {
                        double v = source[j + k];
                        power += v * v;
                        dot += v * output[dest + k];
                    }
                    double similarity = dot / Math.Sqrt(power * energy) - .00015 * Math.Abs(j - expected);
                    if (similarity > score)
                    {
                        score = similarity;
                        best = j;
                    }
                }
            }
            for (int k = 0; k < blend; k++)
            {
                double w = Fade[k];
                output[dest + k] = (short)Math.Round((1 - w) * output[dest + k] + w * source[best + k]);
            }
            if (len > blend)
                Array.Copy(source, best + blend, output, dest + blend, len - blend);
        }
        return output;
    }
}

// Estimate syllable rate from prominent peaks in a smoothed speech envelope.
// Work on fresh audio only, ignoring recognition overlap and long pauses.
static class SpeechPace
{
    public static bool IsRapid(short[] audio)
    {
        int n = audio.Length / 160;
        if (n < 100)
            return false;
        var rms = new double[n];
        double max = 0;
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int j = i * 160; j < (i + 1) * 160; j++)
                sum += (double)audio[j] * audio[j];
            rms[i] = Math.Sqrt(sum / 160);
            max = Math.Max(max, rms[i]);
        }
        double gate = Math.Max(25, max * .08);
        int last = -100, peaks = 0, span = 0, shortGaps = 0, intervals = 0;
        double valley = double.MaxValue, peak = 0;
        int at = 0;
        for (int i = 2; i < n - 2; i++)
        {
            double level = (rms[i - 2] + 2 * rms[i - 1] + 3 * rms[i] + 2 * rms[i + 1] + rms[i + 2]) / 9;
            valley = Math.Min(valley, level);
            if (level > peak && level > gate && level > valley * 1.55)
            {
                peak = level;
                at = i;
            }
            if (peak == 0 || level > peak * .64)
                continue;
            int gap = at - last;
            if (gap >= 7)
            {
                if (gap <= 35)
                {
                    intervals++;
                    span += gap;
                    if (gap <= 14)
                        shortGaps++;
                }
                last = at;
                peaks++;
            }
            peak = 0;
            valley = level;
        }
        return peaks >= 7 && intervals >= 6 && intervals * 14 >= span &&
            shortGaps * 3 >= intervals * 2 && intervals * 4 >= peaks * 3;
    }
}
