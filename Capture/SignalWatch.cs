namespace Scribe;

internal sealed class SignalWatch
{
    long quiet, hot;
    long packet=Environment.TickCount64;
    internal void Observe(short[] pcm)
    {
        int peak=0, clipped=0;
        foreach(short value in pcm)
        {
            int a=Math.Abs((int)value);
            peak=Math.Max(peak,a);
            if(a>=32600) clipped++;
        }
        Interlocked.Exchange(ref packet,Environment.TickCount64);
        if(peak<100) Interlocked.Add(ref quiet,pcm.Length);
        else Interlocked.Exchange(ref quiet,0);
        if(clipped>=3) Interlocked.Exchange(ref hot,Environment.TickCount64+2200);
    }
    internal void Reset()
    {
        Interlocked.Exchange(ref quiet,0);
        Interlocked.Exchange(ref hot,0);
        Interlocked.Exchange(ref packet,Environment.TickCount64);
    }
    internal string Message => Environment.TickCount64-Interlocked.Read(ref packet)>8000
        ? "No audio arriving. Check the selected device."
        : Environment.TickCount64<Interlocked.Read(ref hot) ? "Audio is clipping. Lower the input volume."
        : Interlocked.Read(ref quiet)>=16000*12 ? "12 seconds of silence. Check the source and mute switch." : "";
}
