namespace Scribe;

public partial class MainWindow
{
    // A short mechanical click. No sampled audio, music, or output during capture.
    [DllImport("winmm.dll", ExactSpelling=true)]
    static extern bool PlaySoundW(byte[] data, nint module, uint flags);
    int sounding;
    void SoundCue(bool complete)
    {
        if(!viewPrefs.Sounds || Busy || playing || viewPrefs.Volume<=0 ||
           Interlocked.Exchange(ref sounding,1)!=0) return;
        double volume=Math.Clamp(viewPrefs.Volume,0,1);
        _=Task.Run(()=>{
            try
            {
                int n=complete?2600:780;
                var random=new Random(37);
                using var data=new MemoryStream();
                using var wav=new BinaryWriter(data);
                wav.Write("RIFF"u8);wav.Write(36+n*2);wav.Write("WAVEfmt "u8);
                wav.Write(16);wav.Write((short)1);wav.Write((short)1);
                wav.Write(22050);wav.Write(44100);wav.Write((short)2);wav.Write((short)16);
                wav.Write("data"u8);wav.Write(n*2);
                for(int i=0;i<n;i++)
                {
                    double x=complete && i>1550?i-1550:i;
                    double sample=(random.NextDouble()-.5+.4*Math.Sin(x*.37))*Math.Exp(-x/128);
                    wav.Write((short)(sample*volume*18000));
                }
                PlaySoundW(data.ToArray(),0,6);
            }
            finally { Interlocked.Exchange(ref sounding,0); }
        });
    }
}
