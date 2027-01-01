namespace Scribe;

// Synchronous entry points for worker threads. All COM objects stay on their creating thread.
// The sink receives owned, mono 16 kHz PCM arrays, never a pointer into a driver buffer.
public static partial class Audio
{
    const int Rate = 16000;
    const uint FirstAudio = 0xfffffffd, AllStreams = 0xfffffffe;

    internal static void Decode(string path, Action<short[]> emit, CancellationToken token, Action<int>? duration = null)
    {
        token.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
            throw new FileNotFoundException("This recording is no longer available.", path);
        try
        {
            MFStartup(0x20070, 0);
            IReader? reader = null;
            IMediaType? format = null;
            try
            {
                MFCreateSourceReaderFromURL(path, 0, out reader);
                if (duration != null)
                    duration(DurationMs(reader));
                reader.SetStreamSelection(AllStreams, 0);
                reader.SetStreamSelection(FirstAudio, 1);
                MFCreateMediaType(out format);
                WaveFormat pcm = new()
                {
                    Tag = 1,
                    Channels = 1,
                    SamplesPerSec = Rate,
                    BytesPerSec = Rate * 2,
                    Align = 2,
                    Bits = 16
                };
                MFInitMediaTypeFromWaveFormatEx(format, in pcm, Marshal.SizeOf<WaveFormat>());
                reader.SetCurrentMediaType(FirstAudio, 0, format);
                long total = 0;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    reader.ReadSample(FirstAudio, 0, out _, out uint flags, out _, out ISample? sample);
                    try
                    {
                        if ((flags & 1) != 0)
                            throw new InvalidDataException("Windows could not decode the audio track.");
                        if ((flags & 0x20) != 0)
                            throw new InvalidDataException("The audio format changed during playback. Convert to WAV first.");
                        if (sample != null)
                        {
                            short[] data = ReadPcm(sample);
                            if (data.Length > 0)
                            {
                                total += data.Length;
                                emit(data);
                            }
                        }
                    }
                    finally { Release(sample); }
                    if ((flags & 2) != 0)
                        break;
                }
                if (total == 0)
                    throw new InvalidDataException("The selected recording contains no audio.");
            }
            finally
            {
                Release(format);
                Release(reader);
                MFShutdown();
            }
        }
        catch (DllNotFoundException e)
        {
            throw new InvalidOperationException("Audio import needs Windows Media Foundation. Install the Media Feature Pack and try again.", e);
        }
        catch (COMException e)
        {
            throw new InvalidDataException($"Windows could not read the audio track (0x{e.HResult:X8}). Try a local, unprotected WAV or MP3 file.", e);
        }
    }

    static short[] ReadPcm(ISample sample)
    {
        sample.ConvertToContiguousBuffer(out IBuffer buffer);
        try
        {
            buffer.Lock(out nint data, out int capacity, out int size);
            try
            {
                if (size < 0 || size > capacity || size > 16 * 1024 * 1024 || size % 2 != 0)
                    throw new InvalidDataException("Invalid audio block.");
                short[] pcm = new short[size / 2];
                if (size != 0)
                    Marshal.Copy(data, pcm, 0, pcm.Length);
                return pcm;
            }
            finally { buffer.Unlock(); }
        }
        finally { Release(buffer); }
    }

    static void Release(object? instance)
    {
        if (instance != null)
            Marshal.ReleaseComObject(instance);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat
    {
        public ushort Tag, Channels;
        public int SamplesPerSec, BytesPerSec;
        public ushort Align, Bits, Extra;
    }

    [DllImport("mfplat.dll", PreserveSig = false)]
    static extern void MFStartup(int version, int flags);
    [DllImport("mfplat.dll")]
    static extern int MFShutdown();
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    static extern void MFCreateSourceReaderFromURL(string path, nint attributes, out IReader reader);
    [DllImport("mfplat.dll", PreserveSig = false)]
    static extern void MFCreateMediaType(out IMediaType mediaType);
    [DllImport("mfplat.dll", PreserveSig = false)]
    static extern void MFInitMediaTypeFromWaveFormatEx(IMediaType mediaType, in WaveFormat format, int size);

    // COM members must retain the vtable order in mfreadwrite.h and mfobjects.h.
    // Parameterless placeholders are never called.
    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMediaType
    {
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IReader
    {
        void GetStreamSelection();
        void SetStreamSelection(uint stream, int selected);
        void GetNativeMediaType();
        void GetCurrentMediaType();
        void SetCurrentMediaType(uint stream, nint reserved, IMediaType mediaType);
        void SetCurrentPosition();
        void ReadSample(uint stream, uint control, out uint actual, out uint flags, out long time, out ISample? sample);
        void Flush();
        void GetServiceForStream();
        [PreserveSig] int GetPresentationAttribute(uint stream, in Guid attribute, out Variant value);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Value;
    }
    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref Variant value);
    static int DurationMs(IReader reader)
    {
        Guid duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        int hr = reader.GetPresentationAttribute(uint.MaxValue, in duration, out var value);
        try
        {
            return hr >= 0 && value.Type == 21 && value.Value > 0 ?
                (int)Math.Min(int.MaxValue, value.Value / 10000) : 0;
        }
        finally { PropVariantClear(ref value); }
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISample
    {
        // IMFAttributes, slots 3–32
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUINT32();
        void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString();
        void GetAllocatedString(); void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUINT32(); void SetUINT64();
        void SetDouble(); void SetGUID(); void SetString(); void SetBlob(); void SetUnknown();
        void LockStore(); void UnlockStore(); void GetCount(); void GetItemByIndex(); void CopyAllItems();
        // IMFSample, slots 33–41
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime();
        void GetSampleDuration(); void SetSampleDuration(); void GetBufferCount(); void GetBufferByIndex();
        void ConvertToContiguousBuffer(out IBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBuffer
    {
        void Lock(out nint data, out int capacity, out int size);
        void Unlock();
    }

    static void Capture(bool mic, string id, int pid, Action<short[]> emit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IDevices? devices = null;
        IDevice? device = null;
        IClient? client = null;
        ICapture? capture = null;
        nint mix = 0;
        try
        {
            if (pid != 0)
            {
                client = ProcessClient(pid);
                mix = Marshal.AllocCoTaskMem(Marshal.SizeOf<WaveFormat>());
                Marshal.StructureToPtr(new WaveFormat { Tag=1, Channels=2, SamplesPerSec=44100, BytesPerSec=176400, Align=4, Bits=16 }, mix, false);
            }
            else
            {
                devices = OpenEndpoints();
                devices.GetDevice(id, out device);
                device.Activate(typeof(IClient).GUID, 23, 0, out client);
                client.GetMixFormat(out mix);
            }
            var converter = new Converter(mix);
            const int Loopback = 0x20000;
            // Shared mode, 200 ms of headroom. Poll well before the buffer fills.
            client.Initialize(0, mic ? 0 : Loopback, 2_000_000, 0, mix, 0);
            client.GetService(typeof(ICapture).GUID, out capture);
            token.ThrowIfCancellationRequested();
            client.Start();
            try
            {
                Pump(capture, converter, emit, token);
            }
            finally { client.Stop(); }
        }
        catch (UnauthorizedAccessException e)
        {
            throw new InvalidOperationException(mic
                ? "Microphone access was denied. Allow desktop apps under Windows Settings > Privacy & security > Microphone."
                : "Windows denied access to computer audio. Try a different default playback device.", e);
        }
        catch (COMException e)
        {
            string source = mic ? "microphone" : "playback device";
            throw new InvalidOperationException($"Cannot record from the selected {source} (0x{e.HResult:X8}). Check Windows Sound settings and restart recording.", e);
        }
        finally
        {
            if (mix != 0)
                Marshal.FreeCoTaskMem(mix);
            Release(capture);
            Release(client);
            Release(device);
            Release(devices);
        }
    }

    static void Pump(ICapture capture, Converter converter, Action<short[]> emit, CancellationToken token)
    {
        Stopwatch clock = Stopwatch.StartNew();
        long sent = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            capture.GetNextPacketSize(out uint next);
            if (next == 0)
            {
                // During silence WASAPI loopback can stop producing packets entirely.
                // Leave 80 ms for scheduling jitter, then advance the speech clock in silence.
                long missing = clock.ElapsedMilliseconds * (Rate / 1000) - sent - Rate * 80 / 1000;
                if (missing > Rate * 5)
                    throw new IOException("Audio capture was interrupted. Check the default audio device and start a new recording.");
                if (missing >= Rate / 50)
                {
                    emit(new short[(int)missing]);
                    sent += missing;
                }
                token.WaitHandle.WaitOne(8);
                continue;
            }
            capture.GetBuffer(out nint data, out uint frames, out uint flags, 0, 0);
            if (frames == 0)
                continue;
            short[] block;
            try
            {
                block = converter.Convert(data, checked((int)frames), (flags & 2) != 0);
            }
            finally { capture.ReleaseBuffer(frames); }
            if (block.Length > 0)
            {
                sent += block.Length;
                emit(block);
            }
        }
    }

    // Maintain filter history and fractional position across packets. Applying a
    // low-pass before downsampling keeps high frequencies out of the speech band.
    sealed class Converter
    {
        readonly WaveFormat format;
        readonly bool floating;
        readonly float[] history;
        readonly float[][] kernels;
        readonly int inputRate;
        int cursor, phase;
        readonly StereoMix stereo = new();

        public Converter(nint mix)
        {
            format = Marshal.PtrToStructure<WaveFormat>(mix);
            inputRate = format.SamplesPerSec;
            Guid subtype = format.Tag == 0xfffe && format.Extra >= 22
                ? Marshal.PtrToStructure<Guid>(mix + 24) : Guid.Empty;
            floating = format.Tag == 3 || subtype == new Guid("00000003-0000-0010-8000-00aa00389b71");
            bool integer = format.Tag == 1 || subtype == new Guid("00000001-0000-0010-8000-00aa00389b71");
            if (inputRate is < 8000 or > 384000 || format.Channels is < 1 or > 64 ||
                format.Align * 8 != format.Channels * format.Bits ||
                !(floating && format.Bits == 32 || integer && format.Bits is 16 or 24 or 32))
                throw new NotSupportedException("Unsupported device format. Choose 16-bit or 32-bit stereo, 48 kHz in Windows Sound settings.");

            int taps = 24 * Math.Max(1, (inputRate + Rate - 1) / Rate);
            history = new float[taps];
            kernels = new float[128][];
            double cutoff = 0.46 * Math.Min(1.0, (double)Rate / inputRate);
            for (int p = 0; p < kernels.Length; p++)
            {
                float[] kernel = kernels[p] = new float[taps];
                double center = taps / 2.0 - 1 + (double)p / kernels.Length;
                for (int i = 0; i < taps; i++)
                {
                    double x = 2 * Math.PI * cutoff * (i - center);
                    double window = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (taps - 1));
                    kernel[i] = (float)(window * (x == 0 ? 1 : Math.Sin(x) / x));
                }
                float sum = kernel.Sum();
                for (int i = 0; i < taps; i++)
                    kernel[i] /= sum;
            }
        }

        public unsafe short[] Convert(nint data, int frames, bool silence)
        {
            if (frames < 0 || frames > inputRate * 2 || (!silence && data == 0))
                throw new InvalidDataException("Invalid audio packet from Windows.");
            short[] pcm = new short[(int)((phase + (long)frames * Rate) / inputRate)];
            int written = 0;
            byte* src = (byte*)data;
            for (int frame = 0; frame < frames; frame++)
            {
                float mono = 0, left = 0;
                if (!silence)
                {
                    for (int ch = 0; ch < format.Channels; ch++, src += format.Bits / 8)
                    {
                        float v = floating ? *(float*)src : format.Bits switch
                        {
                            16 => *(short*)src / 32768f,
                            24 => ((src[0] << 8) | (src[1] << 16) | (src[2] << 24)) / 2147483648f,
                            _ => *(int*)src / 2147483648f
                        };
                        if (!float.IsFinite(v))
                            v = 0;
                        if (ch == 0)
                            left = v;
                        mono += v;
                    }
                }
                if (format.Channels == 2)
                    mono = 2 * stereo.Mix(left, mono - left);
                history[cursor] = float.IsFinite(mono) ? mono / format.Channels : 0;
                if (++cursor == history.Length)
                    cursor = 0;
                phase += Rate;
                while (phase >= inputRate)
                {
                    phase -= inputRate;
                    float[] kernel = kernels[phase * kernels.Length / Rate];
                    float value = 0;
                    int pos = cursor;
                    foreach (float coefficient in kernel)
                    {
                        if (--pos < 0)
                            pos = history.Length - 1;
                        value += coefficient * history[pos];
                    }
                    pcm[written++] = (short)Math.Clamp(MathF.Round(value * 32768f), short.MinValue, short.MaxValue);
                }
            }
            return pcm;
        }
    }

    // NAudio already declares the MMDeviceEnumerator COM class. Registering a
    // second managed coclass for its CLSID makes activation order significant.
    // Request the IMMDeviceEnumerator interface directly instead.
    static readonly Guid EndpointClass = new("bcde0395-e52f-467c-8e3d-c4579291692e");

    [DllImport("ole32.dll", ExactSpelling=true)]
    static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IDevices result);

    static IDevices OpenEndpoints()
    {
        const uint InProcessServer = 1;
        Marshal.ThrowExceptionForHR(CoCreateInstance(EndpointClass, 0, InProcessServer, typeof(IDevices).GUID, out var devices));
        return devices;
    }

    internal static void CheckEndpointActivation()
    {
        var devices=OpenEndpoints();
        try
        {
            // Exercise the interface without opening a recording stream.
            // Windows CI may have no endpoint or no running audio service.
            for(int flow=0;flow<=1;flow++)
            {
                try
                {
                    devices.GetDefaultAudioEndpoint(flow,0,out var endpoint);
                    Release(endpoint);
                }
                catch(COMException e) when ((uint)e.HResult is 0x80070490u or 0x88890010u or 0x80070422u or 0x800706BAu) { }
            }
        }
        finally { Release(devices); }
    }

    [ComImport, Guid("a95664d2-9614-4f35-a746-de8db63617e6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevices
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
    }

    [ComImport, Guid("d666063f-1587-4e43-81f1-b948e807363f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        void Activate(in Guid iid, int context, nint parameters, out IClient client);
    }

    [ComImport, Guid("1cb9ad4c-dbfa-4c32-b178-c2f568a703b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IClient
    {
        void Initialize(int mode, int flags, long duration, long period, nint format, nint session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat(out nint format);
        void GetDevicePeriod();
        void Start();
        [PreserveSig] int Stop();
        void Reset();
        void SetEventHandle();
        void GetService(in Guid iid, out ICapture capture);
    }

    [ComImport, Guid("c8adbd64-e71e-48a0-a4de-185c395cd317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICapture
    {
        void GetBuffer(out nint data, out uint frames, out uint flags, nint position, nint qpc);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
