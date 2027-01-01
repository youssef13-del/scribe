using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Scribe;

public sealed partial class AngelArt
{
    static readonly Dictionary<int,BitmapSource[]> EyeFrames = new();
    int blinkIndex;
    internal int BlinkIndex => blinkIndex;
    internal double SwimAngle => turn.Angle;
    internal double BellScale => bell.ScaleY;
    internal double WingFold => leftFold.ScaleX;

    static string[] BlinkRows(string[] original,int frame)
    {
        // Compress the aperture along the sloping lash line, keeping surrounding hair and skin fixed.
        double closure=frame/6d;
        var rows=original.Select(s=>s.ToCharArray()).ToArray();
        for(int x=35;x<=88;x++)
        {
            double u=(x-35d)/53, middle=27-8*u-1.8*Math.Sin(Math.PI*u);
            double half=8.3*Math.Pow(Math.Sin(Math.PI*u),.85);
            int top=(int)Math.Round(middle-half),bottom=(int)Math.Round(middle+half);
            double gap=half*(1-closure);
            for(int y=top;y<=bottom;y++)
            {
                if(y<0||y>=rows.Length)continue;
                double delta=y-middle;
                int from;
                if(Math.Abs(delta)<=gap && gap>.5)
                    from=(int)Math.Round(middle+delta*half/gap);
                else if(delta<0)
                    from=Math.Max(0,top-1-(int)Math.Round((gap+delta)*-.25));
                else
                    from=Math.Min(rows.Length-1,bottom+1+(int)Math.Round((delta-gap)*.25));
                char c=original[Math.Clamp(from,0,rows.Length-1)][x];
                if(closure>.65&&Math.Abs(delta)<.75) c=closure>.9?'#':'x';
                rows[y][x]=c;
                rows[y][x+115]='2';
            }
        }
        return rows.Select(r=>new string(r)).ToArray();
    }

    void SetBlink(int index)
    {
        if(index==blinkIndex)return;
        blinkIndex=index;
        if(index==0)
        {
            var open=ArtLayers("eye");
            for(int i=0;i<plates.Length;i++)plates[i].OpacityMask=new ImageBrush(open[i]);
            return;
        }
        if(!EyeFrames.TryGetValue(index,out var masks))EyeFrames[index]=masks=Render("eye",index);
        for(int i=0;i<plates.Length;i++)plates[i].OpacityMask=new ImageBrush(masks[i]);
    }

    void PoseSubject(string id,double t,double a,double pulse,AngelMotion m,bool rest)
    {
        turn.Angle=0;
        leftFold.ScaleX=rightFold.ScaleX=1;
        bell.ScaleX=bell.ScaleY=1;
        switch(id)
        {
            case "angel":
            case "moth":
            case "raven":
                double flap=m.Wings ? (.5+.5*Math.Sin(t*(id=="moth"?3.4:2.1)))*a : 0;
                leftFold.ScaleX=rightFold.ScaleX=1-flap*(id=="moth"?.15:.055);
                if(m.Audio)leftFold.ScaleX=rightFold.ScaleX=leftFold.ScaleX-pulse*.04*a;
                break;
            case "eye":
                // A short, full blink every few seconds, followed by a longer open hold.
                double phase=t%4.9;
                double blink=phase>=4.35 ? Math.Sin(Math.PI*(phase-4.35)/.55) : 0;
                SetBlink(a>0&&m.Wings&&!rest ? Math.Clamp((int)Math.Round(blink*6),0,6) : 0);
                halo.ScaleX=halo.ScaleY=1;
                lift.Y=0;
                breath.ScaleX=breath.ScaleY=1;
                hair.AngleX=0;
                break;
            case "koi":
                turn.Angle=m.Wings ? (t*9*a)%360 : 0;
                lift.Y=m.Floating ? Math.Sin(t*.9)*3*a : 0;
                break;
            case "jelly":
                bell.ScaleX=1+(m.Wings ? Math.Sin(t*2.1)*.045*a : 0);
                bell.ScaleY=1-(m.Wings ? Math.Sin(t*2.1)*.065*a : 0);
                hair.AngleX=m.Hair ? Math.Sin(t*2.1-.6)*5*a : 0;
                break;
            case "rose":
                turn.Angle=m.Wings ? Math.Sin(t*1.12)*2.4*a : 0;
                lift.Y=0;
                hair.AngleX=m.Hair ? Math.Sin(t*1.3)*1.5*a : 0;
                break;
            case "kitsune":
                turn.Angle=m.Wings ? Math.Sin(t*1.1)*1.8*a : 0;
                hair.AngleX=m.Hair ? Math.Sin(t*1.9)*4*a : 0;
                break;
            case "eclipse":
                lift.Y=0;
                halo.ScaleX=halo.ScaleY=1+(m.Halo ? Math.Sin(t*1.25)*.025*a : 0);
                plates[4].Opacity=1-(m.Halo ? (.5+.5*Math.Sin(t*2.4))*.18*a : 0);
                break;
            case "hourglass":
                lift.Y=0;
                breath.ScaleX=breath.ScaleY=1;
                halo.ScaleX=halo.ScaleY=1;
                break;
            case "serpent":
                turn.Angle=m.Wings ? Math.Sin(t*.92)*1.2*a : 0;
                hair.AngleX=m.Hair ? Math.Sin(t*1.65)*3*a : 0;
                break;
        }
    }
}

