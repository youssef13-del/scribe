using NAudio.CoreAudioApi;

namespace Scribe;

public static partial class Audio
{
    internal record Endpoint(string Id, string Name);
    internal static List<Endpoint> Devices(bool mic)
    {
        var result = new List<Endpoint> { new("", "Follow Windows default") };
        using var devices = new MMDeviceEnumerator();
        foreach (var d in devices.EnumerateAudioEndPoints(mic ? DataFlow.Capture : DataFlow.Render, DeviceState.Active))
            using (d)
            {
                try { result.Add(new(d.ID, d.FriendlyName)); }
                catch (COMException) { /* An unplugged endpoint must not hide the rest. */ }
            }
        return result;
    }

    static string DefaultId(bool mic)
    {
        using var devices = new MMDeviceEnumerator();
        var flow=mic ? DataFlow.Capture : DataFlow.Render;
        using var device = devices.GetDefaultAudioEndpoint(flow, Role.Console);
        return device.ID;
    }

    sealed class SwitchDevice : Exception { }
    static void Route(bool mic, string selection, Process? app, Action<short[]> emit, CancellationToken token, Action<string> notify)
    {
        long failed = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                bool follow = app == null && string.IsNullOrEmpty(selection);
                var id = follow ? DefaultId(mic) : selection;
                long check = Environment.TickCount64;
                Capture(mic, id, app?.Id ?? 0, block =>
                {
                    if (Environment.TickCount64 - check >= 1000)
                    {
                        check = Environment.TickCount64;
                        if (app?.HasExited == true) throw new IOException("Selected application closed.");
                        if (follow && id != DefaultId(mic)) throw new SwitchDevice();
                    }
                    if (failed != 0) notify("Audio reconnected. Check for a gap.");
                    failed = 0;
                    emit(block);
                }, token);
            }
            catch (SwitchDevice) { notify("Following the new default audio device."); }
            catch (Exception e) when (app == null && (e is COMException || e.InnerException is COMException))
            {
                if (failed == 0)
                {
                    failed = Environment.TickCount64;
                    notify("Device unavailable. Reconnecting for up to 15 seconds…");
                }
                if (Environment.TickCount64 - failed >= 15000)
                {
                    var source=mic ? "microphone" : "playback device";
                    var advice=string.IsNullOrEmpty(selection) ? "Choose a default device in Windows Sound settings." :
                        "Reconnect it or change the device under Settings → Recording.";
                    throw new IOException($"The {source} is unavailable. {advice}",e);
                }
                token.WaitHandle.WaitOne(500);
            }
        }
    }

    // Separate capture threads feed one monotonic 20 ms clock. Bound drift and
    // discard old packets instead of letting a disconnected endpoint block its peer.
    internal sealed class Buffer16
    {
        readonly Queue<short> samples = new();
        int generation;
        // Called under the shared input/output lock.
        public void Push(short[] packet, int epoch)
        {
            if (generation != epoch) samples.Clear();
            generation = epoch;
            if ((epoch & 1) != 0) return;
            foreach (short s in packet) samples.Enqueue(s);
            while (samples.Count > 6400) samples.Dequeue();
        }
        public int Available(int epoch) => generation == epoch ? samples.Count : 0;
        public short[] Read(int epoch)
        {
            var frame = new short[320];
            if (generation == epoch)
                for (int i = 0; i < frame.Length && samples.TryDequeue(out var s); i++) frame[i] = s;
            return frame;
        }
    }

    // Subtract the correlated component only when playback strongly matches
    // the microphone. Keep independent near-end speech intact.
    internal sealed class Mixer
    {
        readonly short[] history = new short[3520];
        public short[] Mix(short[] mic, short[] output, bool echo)
        {
            Array.Copy(history, 320, history, 0, 3200);
            output.CopyTo(history, 3200);
            double best = .55, gain = 0;
            int offset = 0;
            if (echo)
            {
                double energy = 1;
                for (int i = 0; i < 320; i += 4) energy += (double)mic[i] * mic[i];
                for (int j = 0; j <= 3200; j += 2)
                {
                    double power = 1, dot = 0;
                    for (int i = 0; i < 320; i += 4)
                    {
                        double x = history[j+i];
                        dot += x * mic[i];
                        power += x * x;
                    }
                    double score = dot * dot / (power * energy);
                    if (power > 800000 && score > best)
                    {
                        best = score;
                        offset = j;
                        gain = Math.Clamp(dot / power, -2, 2);
                    }
                }
            }
            var result = new short[320];
            for (int i = 0; i < result.Length; i++)
                result[i] = (short)Math.Clamp(.8 * (mic[i] - gain * history[offset+i] + output[i]), -32768, 32767);
            return result;
        }
    }

    internal static void Record(int mode, Recording recording, Process? app, Action<short[]> emit,
        CancellationToken token, Action<string> notify)
    {
        var settings = recording.Options;
        if (mode is < 0 or > 4 || (mode >= 3) != (app != null))
            throw new ArgumentException("Select an audio source.");
        if (mode is 0 or 1 or 3)
        {
            Route(mode == 1, mode == 1 ? settings.Input : settings.Output, app, emit, token, notify);
            return;
        }
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        var input = new Buffer16();
        var output = new Buffer16();
        var mixer = new Mixer();
        var gate = new object();
        int previous = recording.PauseGeneration;
        void Enqueue(Buffer16 buffer, short[] block)
        {
            int epoch = recording.PauseGeneration;
            lock (gate)
                if (!cancel.IsCancellationRequested) buffer.Push(block, epoch);
        }
        bool PumpFrame(bool draining)
        {
            int epoch = recording.PauseGeneration;
            short[] mic, playback;
            int remaining;
            lock (gate)
            {
                remaining = Math.Max(input.Available(epoch), output.Available(epoch));
                if (draining && remaining == 0) return false;
                mic = input.Read(epoch);
                playback = output.Read(epoch);
            }
            if (epoch != previous)
            {
                mixer = new Mixer();
                previous = epoch;
            }
            var frame = mixer.Mix(mic, playback, settings.Echo);
            if (epoch == recording.PauseGeneration)
            {
                recording.Pair=(mic,playback,epoch);
                try { emit(draining && remaining < frame.Length ? frame[..remaining] : frame); }
                finally { recording.Pair=null; }
            }
            return true;
        }
        Task Start(bool mic, Buffer16 buffer) => Task.Factory.StartNew(() =>
        {
            try { Route(mic, mic ? settings.Input : settings.Output, mic ? null : app, packet => Enqueue(buffer, packet), cancel.Token, notify); }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            finally { cancel.Cancel(); }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var a = Start(true, input);
        var b = Start(false, output);
        try
        {
            long next = Environment.TickCount64 + 120;
            while (!cancel.Token.WaitHandle.WaitOne((int)Math.Clamp(next - Environment.TickCount64, 0, 120)))
            {
                if (Environment.TickCount64 - next > 2000) throw new IOException("Meeting capture was interrupted.");
                PumpFrame(false);
                next += 20;
            }
            while (PumpFrame(true)) { }
        }
        finally
        {
            cancel.Cancel();
            Task.WhenAll(a, b).GetAwaiter().GetResult();
        }
    }
}
