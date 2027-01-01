using Microsoft.ML.OnnxRuntime;
using System.Security.Cryptography;
using System.Net.Http;
using System.Numerics;
namespace Scribe;

internal static class SpeakerModel
{
    internal static readonly string FileName=Path.Combine(Path.GetDirectoryName(Library.Root)!,"models","campplus.onnx");
    const int Size=29596979;
    const string Hash="98daf9bcf1c8abf3db374fec4c27a5eda7c58705bb3f180d057b085a72a88bb5";
    const string Url="https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_speech_campplus_sv_en_voxceleb_16k.onnx";
    internal static byte[] Verified(string file)
    {
        if(new FileInfo(file).Length!=Size) throw new InvalidDataException("Reinstall the speaker model.");
        var data=File.ReadAllBytes(file);
        if(!Hash.Equals(Convert.ToHexString(SHA256.HashData(data)),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Speaker model checksum mismatch.");
        return data;
    }
    internal static async Task Install(string file,CancellationToken token)
    {
        using var web=new HttpClient { Timeout=TimeSpan.FromMinutes(5),MaxResponseContentBufferSize=Size };
        var data=await web.GetByteArrayAsync(Url,token);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp,data,token);
            Verified(temp);
            token.ThrowIfCancellationRequested();
            File.Move(temp,file,true);
        }
        finally { File.Delete(temp); }
    }

    // 25 ms Povey windows, 10 ms stride and 80 log-Mel bands at 16 kHz.
    static readonly double[] Window=Enumerable.Range(0,400).Select(i=>Math.Pow(.5-.5*Math.Cos(2*Math.PI*i/399),.85)).ToArray();
    static readonly Complex[] Roots=Enumerable.Range(0,256).Select(i=>Complex.FromPolarCoordinates(1,-2*Math.PI*i/512)).ToArray();
    static readonly double[] Bands=Enumerable.Range(0,256).Select(i=>
        81*Math.Log((700+i*16000.0/512)/720)/Math.Log(8700.0/720)).ToArray();
    static float[] Features(short[] pcm)
    {
        int frames=1+(pcm.Length-400)/160;
        var features=new float[frames*80];
        var fft=new Complex[512];
        var sums=new double[80];
        for(int t=0;t<frames;t++)
        {
            Array.Clear(fft);
            int offset=t*160;
            double mean=0;
            for(int i=0;i<400;i++)mean+=pcm[offset+i]/400d;
            for(int i=0;i<400;i++)
                fft[i]=(pcm[offset+i]-mean-.97*(pcm[offset+Math.Max(0,i-1)]-mean))*Window[i];
            for(int i=1,j=0;i<512;i++)
            {
                int bit=256;
                for(;(j&bit)!=0;bit>>=1)j^=bit;
                j^=bit;
                if(i<j)(fft[i],fft[j])=(fft[j],fft[i]);
            }
            for(int n=2;n<=512;n*=2)
                for(int i=0;i<512;i+=n)
                    for(int k=0;k<n/2;k++)
                    {
                        var a=fft[i+k];var b=fft[i+k+n/2]*Roots[k*512/n];
                        fft[i+k]=a+b;fft[i+k+n/2]=a-b;
                    }
            for(int k=1;k<256;k++)
            {
                double power=fft[k].Real*fft[k].Real+fft[k].Imaginary*fft[k].Imaginary;
                int b=(int)Bands[k];double fraction=Bands[k]-b;
                if(b>0 && b<=80)features[t*80+b-1]+=(float)(power*(1-fraction));
                if(b<80)features[t*80+b]+=(float)(power*fraction);
            }
            for(int b=0;b<80;b++)sums[b]+=features[t*80+b]=MathF.Log(Math.Max(1.1921e-7f,features[t*80+b]));
        }
        for(int i=0;i<features.Length;i++)features[i]-=(float)(sums[i%80]/frames);
        return features;
    }
    static void Normalize(float[] vector)
    {
        float norm=MathF.Sqrt(vector.Sum(v=>v*v));
        if(!float.IsFinite(norm)||norm<1e-8)throw new InvalidDataException("No usable voice signal.");
        for(int i=0;i<vector.Length;i++)vector[i]/=norm;
    }
    internal static int Cluster(List<float[]> centers,float[] v)
    {
        Normalize(v);
        int best=-1;float value=-2;
        for(int i=0;i<centers.Count;i++)
        {
            float dot=0;
            for(int j=0;j<v.Length;j++)dot+=centers[i][j]*v[j];
            if(dot>value){value=dot;best=i;}
        }
        if(value<.45f && centers.Count<16){centers.Add(v);return centers.Count;}
        if(value<.30f)return 0;
        var c=centers[best];
        for(int j=0;j<c.Length;j++)c[j]=.8f*c[j]+.2f*v[j];
        Normalize(c);
        return best+1;
    }
    internal static int[] Analyze(string model,string audio,Line[] phrases,IProgress<int>? progress,CancellationToken token)
    {
        using var opt=new SessionOptions { IntraOpNumThreads=2, InterOpNumThreads=1 };
        using var session=new InferenceSession(Verified(model),opt);
        using var run=new RunOptions();
        var input=session.InputMetadata.Keys.Single();
        var output=session.OutputMetadata.Keys.First();
        using var stream=File.OpenRead(audio);
        var centers=new List<float[]>();
        var groups=new int[phrases.Length];
        for(int i=0;i<phrases.Length;i++)
        {
            token.ThrowIfCancellationRequested();
            if(i%5==0)progress?.Report(i);
            var line=phrases[i];
            int ms=Math.Min(5000,line.End-line.Start);
            if(line.Speaker.Length!=0 || ms<700 || line.Start<0 || 44+line.End*32L>stream.Length)continue;
            stream.Position=44+32L*(line.Start+(line.End-line.Start-ms)/2);
            var samples=new short[ms*16];
            stream.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
            if(!samples.Any(s=>Math.Abs((int)s)>140))continue;
            var values=Features(samples);
            using var f=OrtValue.CreateTensorValueFromMemory(values,new long[]{1,values.Length/80,80});
            using var result=session.Run(run,new[]{input},new[]{f},new[]{output});
            groups[i]=Cluster(centers,result.First().GetTensorDataAsSpan<float>().ToArray());
        }
        return groups;
    }
}
