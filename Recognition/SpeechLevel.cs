namespace Scribe;

// The recognition copy is mono 16 kHz PCM. Leave the saved recording untouched.
// Use adjacent frames for look-ahead so gain changes do not clip consonants.
static class SpeechLevel
{
    const int Frame = 320;
    public static bool Balance(short[] pcm, out bool noisy)
    {
        noisy = false;
        if (pcm.Length == 0)
            return false;
        int n = (pcm.Length + Frame - 1) / Frame;
        var peaks = new int[n];
        var levels = new double[n];
        int crossings = 0;
        for (int i = 0; i < pcm.Length; i++)
        {
            int v = pcm[i], k = i / Frame;
            peaks[k] = Math.Max(peaks[k], Math.Abs(v));
            levels[k] += (double)v * v;
            if (i > 0 && (v < 0) != (pcm[i - 1] < 0))
                crossings++;
        }
        for (int k = 0; k < n; k++)
            levels[k] = Math.Sqrt(levels[k] / Math.Min(Frame, pcm.Length - k * Frame));
        if (n >= 20)
        {
            // Stationary broadband noise has many crossings and little modulation.
            var sorted = (double[])levels.Clone();
            Array.Sort(sorted);
            double low = sorted[n / 10], high = sorted[n * 95 / 100];
            // Percentiles alone miss a short answer surrounded by several
            // seconds of hiss. Keep local bursts lasting at least 60 ms.
            if (crossings > pcm.Length * .38 && high < 1.24 * low)
            {
                int consecutive = 0;
                foreach (double level in levels)
                {
                    consecutive = level > 1.35 * low ? consecutive + 1 : 0;
                    if (consecutive == 3)
                        break;
                }
                if (consecutive < 3)
                    return false;
            }
            // Suppress persistent backgrounds only when the measured floor is high.
            noisy = low > 90 && high > low * 1.3 && low > high * .16;
        }

        var gains = new double[n + 1];
        for (int k = 0; k <= n; k++)
        {
            int peak = 0;
            double level = 0;
            for (int j = Math.Max(0, k - 9); j < Math.Min(n, k + 9); j++)
            {
                peak = Math.Max(peak, peaks[j]);
                level = Math.Max(level, levels[j]);
            }
            gains[k] = level < 4 ? 1 : Math.Clamp(Math.Min(150 / (level + 1), 22000.0 / (peak + 1)), 1, 48);
        }
        for (int k = 0; k < n; k++)
        {
            if (gains[k] == 1 && gains[k + 1] == 1)
                continue;
            int start = k * Frame, end = Math.Min(start + Frame, pcm.Length);
            double step = (gains[k + 1] - gains[k]) / Frame;
            for (int i = start; i < end; i++)
                pcm[i] = (short)Math.Clamp(Math.Round(pcm[i] * (gains[k] + step * (i - start))), -32768, 32767);
        }
        return true;
    }

    public static bool PreviewReady(List<(float Level, bool Active)> frames)
    {
        int strong = 0, soft = 0;
        float min = float.MaxValue, max = 0;
        for (int i = Math.Max(0, frames.Count - 23); i < frames.Count; i++)
        {
            var x = frames[i].Level;
            min = Math.Min(min, x);
            max = Math.Max(max, x);
            if (x >= 110)
                strong++;
            if (x >= 6)
                soft++;
        }
        return strong >= 6 || (soft >= 6 && max > Math.Max(8, 4 * min));
    }
}

// Live devices sometimes carry a polarity-inverted copy of a microphone.
// Track cancellation over a short window and crossfade to one channel only
// when averaging would erase nearly all of the signal.
sealed class StereoMix
{
    double combined, power;
    float weight;
    public float Mix(float left, float right)
    {
        float mid = (left + right) * .5f;
        combined += .003 * (mid * mid - combined);
        power += .003 * ((left * left + right * right) * .5 - power);
        bool cancelled = power > 1e-10 && combined < .025 * power;
        weight = Math.Clamp(weight + (cancelled ? .005f : -.005f), 0, 1);
        return mid + weight * (left - mid);
    }
}
