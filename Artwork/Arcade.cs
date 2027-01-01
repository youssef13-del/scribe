using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Scribe;

// One low-priority clock drives only the visible decorative surfaces.
public sealed class ArcadeField : FrameworkElement
{
    internal static readonly string[] Scenes = ["Vector grid","Starfield","Code rain","Sunset","Mountains","Fireflies","Ocean","Tape drift","Static","Black"];
    internal int Mode;
    internal double Time, Density=.65, Lines=.16, Glow=.25;
    protected override void OnRender(DrawingContext g)
    {
        double w=ActualWidth,h=ActualHeight,t=Time;
        if(w<4 || h<4) return;
        if(Mode==9) { g.DrawRectangle(Brushes.Black,null,new Rect(0,0,w,h)); return; }
        if (TryFindResource("StageText") is not SolidColorBrush ink) return;
        var pen=new Pen(ink,1);
        var amber=new SolidColorBrush(Color.FromRgb(255,195,97));
        void Bar(Brush b,double x,double y,double width,double height) =>
            g.DrawRectangle(b,null,new Rect(Math.Round(x),Math.Round(y),width,height));
        void Line(double x,double y,double u,double v)=>g.DrawLine(pen,new Point(x,y),new Point(u,v));
        if(Glow>0)
        {
            var c=ink.Color;
            var light=new RadialGradientBrush(c,Color.FromArgb(0,c.R,c.G,c.B));
            g.PushOpacity(Glow*.32);
            g.DrawEllipse(light,null,new Point(.725*w,.48*h),.33*w,.57*h);
            g.Pop();
        }
        for(int i=0;i<140*Density;i++)
        {
            double x=((i*73.714+(Mode==1?t*5:0))%1000)/1000*w;
            double y=((i*137.251+(Mode==5?t*18:0))%523)/523*h;
            if(x<w*.43 && y>h*.16 && y<h*.84)continue;
            if(Mode==5)x+=Math.Sin(i+t)*6;
            g.PushOpacity(.38+.25*Math.Sin(i*17+t*1.7));
            if(i%12==0){Bar(amber,x-2,y,5,1); Bar(amber,x,y-2,1,5);}
            else Bar(ink,x,y,1+i%2,1+i%2);
            g.Pop();
        }
        double horizon=h*.79;
        if(Mode==3)
        {
            double radius=Math.Min(w*.20,h*.36);
            g.PushOpacity(.35);
            for(int dy=0;dy<radius*2;dy+=5)
            {
                double dx=Math.Sqrt(Math.Max(0,radius*radius-Math.Pow(radius-dy,2)));
                Bar(amber,w*.72-dx,h*.5-radius+dy,dx*2,dy>radius?2:4);
            }
            g.Pop();
        }
        g.PushOpacity(.23);
        if(Mode is 0 or 3)
        {
            for(int n=-15;n<=15;n++) Line(w*(.5+n*.022),horizon,w*(.5+n*.11),h);
            Line(0,horizon,w,horizon);
            for(int n=0;n<8;n++)
            {
                double f=(n+t*.67)%8/8;
                double y=horizon+f*f*(h-horizon);
                Line(0,y,w,y);
            }
        }
        if(Mode==4 || Mode==6)
        {
            for(int layer=0;layer<5;layer++)
            for(int x=0;x<w;x+=4)
            {
                double Surface(double u)=>h*(.77+layer*.048)+h*(Mode==4?.095:.018)*
                    (Math.Sin(u*.03+t*(layer+1)*.22+layer)+.45*Math.Sin(u*.084-t*.45));
                Line(x,Surface(x),x+4,Surface(x+4));
            }
        }
        if(Mode==2)
        {
            for(int i=0;i<36*Density;i++)
            for(int k=0;k<8;k++)
            {
                double x=(i*91)%w,y=(t*(18+i%7*6)+i*41+k*11)%h;
                if(x<w*.43 && y>h*.16 && y<h*.84)continue;
                int code=(i*17+k*37)%3;
                if(code!=0)Bar(ink,x,y,1,6);
                if(code!=1)Bar(ink,x-2,y+3,5,1);
            }
        }
        if(Mode==7)for(int i=0;i<16;i++) Bar(ink,(i*117+t*99)%w,(i*3+t*21)%h,7+i*5,1);
        if(Mode==8)for(int i=0;i<1500*Density;i++) Bar(ink,Math.Abs(Math.Sin(i*91+Math.Floor(t*6)))*w,(i*97.173)%h,2,1);
        g.Pop();
        g.PushOpacity(Lines);
        for(int y=0;y<h;y+=4)Bar(Brushes.Black,0,y,w,1);
        g.Pop();
        foreach(double x in new[]{0d,w-1})foreach(double y in new[]{0d,h-1})
        {Line(x,y,x+(x==0?13:-13),y);Line(x,y,x,y+(y==0?13:-13));}
    }
}

public sealed class ArcadeDeck : FrameworkElement
{
    internal double Time;
    internal bool Running;
    protected override void OnRender(DrawingContext g)
    {
        double w=ActualWidth,h=ActualHeight;
        if(w<36||h<12)return;
        if (TryFindResource("Link") is not Brush ink) return;
        if (TryFindResource("Edge") is not Brush edge) return;
        if(Running)
        {
            foreach(double x in new[]{12d,w-12})
            {
                var center=new Point(x,h/2);
                g.DrawEllipse(null,new Pen(ink,1),center,10,10);
                for(int i=0;i<3;i++)
                {
                    double angle=Time*2.4+i*Math.PI*2/3;
                    g.DrawEllipse(ink,null,new Point(x+5*Math.Cos(angle),h/2+5*Math.Sin(angle)),2,2);
                }
            }
        }
        else for(int i=0;i<w-3;i+=6)
        {
            double f=.5+.5*Math.Cos(i*.038-Time*1.7);
            int n=(int)(1+4*f*f*(.5+.5*Math.Sin(i*.17+Time*2)));
            for(int j=1-n;j<n;j++)
                g.DrawRectangle(n>3 && j==0?ink:edge,null,new Rect(i,h/2+4*j,3,2));
        }
    }
}

public partial class MainWindow
{
    readonly DispatcherTimer arcadeClock=new(DispatcherPriority.Background);
    readonly Stopwatch arcadeWatch=new();
    double elapsedArcade;
    void ApplyArcade()
    {
        var p=viewPrefs;
        ArcadeSky.Mode=Math.Clamp(p.Scene,0,ArcadeField.Scenes.Length-1);
        ArcadeSky.Density=Math.Clamp(p.Density,0,1);
        ArcadeSky.Lines=Math.Clamp(p.Scanlines,0,1);
        ArcadeSky.Glow=Math.Clamp(p.Glow,0,1);
        ArcadeSky.InvalidateVisual();
        Timer.FontFamily=new FontFamily("Consolas");
        Lines.FontSize=Math.Clamp(p.ReadingSize,14,24);
        Lines.FontFamily=new FontFamily(p.MonoReading?"Consolas":"Segoe UI");
        arcadeClock.Tick-=ArcadeFrame;
        arcadeClock.Tick+=ArcadeFrame;
        arcadeClock.Interval=TimeSpan.FromSeconds(1d/(p.Fps is 15 or 60?p.Fps:30));
        arcadeWatch.Restart();
        ArcadePlayback();
    }
    void ArcadePlayback()
    {
        bool active=(!Saved || job!=null) && IsLoaded && IsVisible && WindowState!=WindowState.Minimized && !closed &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast &&
            viewPrefs.Motion is {Enabled:true,Intensity:>0} && job?.Paused!=true;
        if (active && !arcadeClock.IsEnabled) arcadeWatch.Restart();
        arcadeClock.IsEnabled=active;
        Deck.Running=job!=null;
        Deck.Visibility=ShowIf(!Saved || job!=null);
        Deck.InvalidateVisual();
    }
    void ArcadeFrame(object? sender,EventArgs e)
    {
        double dt=arcadeWatch.Elapsed.TotalSeconds;
        arcadeWatch.Restart();
        elapsedArcade+=Math.Min(.1,dt)*viewPrefs.Motion.Rate;
        if(ArcadeSky.IsVisible && ArcadeSky.Mode!=9)
        {
            ArcadeSky.Time=elapsedArcade;
            ArcadeSky.InvalidateVisual();
        }
        if(Deck.IsVisible)
        {
            Deck.Time=elapsedArcade;
            Deck.InvalidateVisual();
        }
    }
    void DisplayOptions()
    {
        var dialog=new Window { Title="Arcade display",Owner=this,Width=Math.Min(405,SystemParameters.WorkArea.Width),Height=Math.Min(595,SystemParameters.WorkArea.Height),WindowStartupLocation=WindowStartupLocation.CenterOwner };
        ThemeDialog(dialog);
        var box=new StackPanel { Margin=new Thickness(22) };
        dialog.Content=new ScrollViewer { Content=box,VerticalScrollBarVisibility=ScrollBarVisibility.Auto };
        var p=viewPrefs;
        void Label(string title)=>box.Children.Add(new TextBlock { Text=title,Margin=new Thickness(0,9,0,5) });
        ComboBox Pick(string title,string[] items,int index)
        {
            Label(title);
            var c=new ComboBox {ItemsSource=items,SelectedIndex=Math.Clamp(index,0,items.Length-1)};
            box.Children.Add(c);
            return c;
        }
        Slider Range(string title,double v,double lo=0,double hi=1)
        {
            Label(title);
            var c=new Slider { Minimum=lo,Maximum=hi,Value=v,TickFrequency=(hi-lo)/20 };
            box.Children.Add(c);
            return c;
        }
        CheckBox Option(string name,bool state)
        {
            var c=new CheckBox { Content=name,IsChecked=state,Margin=new Thickness(0,8,0,3) };
            box.Children.Add(c);
            return c;
        }
        var scene=Pick("Background",ArcadeField.Scenes,p.Scene);
        int[] rates=[15,30,60];
        var fps=Pick("Frame limit",["15 fps  /  low power","30 fps","60 fps"],Array.IndexOf(rates,p.Fps));
        var density=Range("Particle density",p.Density);
        var scan=Range("Scanlines",p.Scanlines);
        var glow=Range("Glow",p.Glow);
        var size=Range("Transcript size",p.ReadingSize,14,24);
        var mono=Option("Monospaced transcript",p.MonoReading);
        var sound=Option("Button and export sounds",p.Sounds);
        var volume=Range("Sound volume",p.Volume);
        var save=new Button { Content="Apply",IsDefault=true,Margin=new Thickness(0,16,0,0) };
        var cancel=new Button { Content="Cancel",IsCancel=true,Margin=new Thickness(0,16,8,0) };
        var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right };
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        box.Children.Add(actions);
        save.Click+=(_,_)=>{
            p.Scene=scene.SelectedIndex;p.Fps=rates[fps.SelectedIndex];
            p.Motion=p.Motion with { Fps=p.Fps };
            p.Scanlines=scan.Value;p.Glow=glow.Value;p.Density=density.Value;
            p.MonoReading=mono.IsChecked==true;p.ReadingSize=size.Value;
            p.Sounds=sound.IsChecked==true;p.Volume=volume.Value;
            ApplyStudioTheme();SaveViewPrefs();dialog.Close();
        };
        dialog.ShowDialog();
    }
}
