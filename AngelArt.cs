using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Scribe;

// Draw the engraving once. Only cached layers move, never individual glyphs.
public sealed class AngelArt : Viewbox
{
    const int WidthCells = 137, HeightCells = 69;
    readonly Grid layers = new() { Width = WidthCells * 6.6, Height = HeightCells * 12 };
    Window? host;
    bool moving;

    public AngelArt()
    {
        Child = layers;
        IsHitTestVisible = false;
        Stretch = Stretch.Uniform;
        var sky = new Plate();
        var random = new Random(48);
        for (int i = 0; i < 470; i++)
            sky.Dot(random.Next(-67,68), random.Next(2,65), i%13 == 0 ? '+' : '.');
        foreach (var radius in new[] { 18, 20, 37, 52 })
            sky.Ring(0, 24, radius, radius * .49, radius == 20 ? ':' : '-');
        for (int x = -40; x <= 40; x += 8)
        {
            int end = 66 - Math.Abs(x)/2 - random.Next(6);
            for (int y = 30; y < end; y++)
                sky.Dot(x,y, y%9 == 0 ? '+' : '|');
            sky.Dot(x,end,'o');
        }
        foreach (var sign in new[] { -1, 1 })
        {
            sky.Ring(sign*31,33,14,7,':');
            sky.Ring(sign*31,33,12,6,'+');
            for (int j=0; j<120; j++)
            {
                double a = j*.09;
                sky.Dot(sign*(31+j*.09*Math.Cos(a)),33+j*.045*Math.Sin(a),'~');
            }
            for (int x=24; x<65; x++)
                sky.Dot(sign*x,20,x%12 == 0 ? '+' : '-');
            for (int y=3; y<67; y++)
                sky.Dot(0,y,y%6 == 0 ? '+' : '|');
        }
        Add(sky, .58);
        foreach (int side in new[] { -1, 1 })
        {
            var wing = new Plate();
            // Three overlapping rows of flight feathers, rooted at the shoulders.
            for (int row = 0; row < 3; row++)
            for (int i = 0; i < 17; i++)
            {
                double angle = (i-11)*.091;
                double length = (60 - i*1.55 - row*11) * (1 + .08*Math.Cos(i*4));
                for (int j = 0; j <= 100; j++)
                {
                    double t = j*.01, r = t*length;
                    double x = 6 + r*Math.Cos(angle) + 4*Math.Sin(Math.PI*t);
                    double y = 26 + r*Math.Sin(angle)*.43 - 6*Math.Sin(Math.PI*t) - 1*t;
                    wing.Dot(side*x,y, t < .34 ? '@' : side == 1 ? '/' : '\\');
                    if (j < 72)
                        wing.Dot(side*x,y+1, t < .4 ? '%' : i%2 == 0 ? ':' : '~');
                }
            }
            Add(wing,.9);
        }
        var body = new Plate();
        body.Ring(0,14,10,2,'=');
        body.Ring(0,14,8,1,'-');
        body.Dot(0,11,'+');
        for (int y = 17; y <= 60; y++)
        {
            double w = y < 24 ? Math.Sqrt(Math.Max(1, 1-Math.Pow((y-20)/3.7,2)))*5 :
                y < 33 ? 10-(y-24)*.6 : 5+(y-33)*.44;
            for (int x = -(int)w; x <= (int)w; x++)
            {
                if (y > 53 + 6*Math.Cos(x*.67)) continue;
                double fold = Math.Cos(x*12/w + y*.23);
                body.Dot(x,y,y < 24 ? (x < -2 ? ':' : '@') : Math.Abs(x)>w-1 ? '/' :
                    fold > .4 ? '#' : fold > -.4 ? '|' : '.');
            }
            if (y is >= 25 and <= 38)
                foreach (var sign in new[] { -1,1 })
                {
                    double arm = 9 + (y-25)*1.1;
                    body.Dot(sign*arm,y,'@');
                    body.Dot(sign*(arm+1),y,';');
                }
        }
        Add(body,1);
        Loaded += (_,_) => { host = Window.GetWindow(this); if (host != null) host.StateChanged += Update; Update(null,EventArgs.Empty); };
        Unloaded += (_,_) => { if (host != null) host.StateChanged -= Update; host = null; Update(null,EventArgs.Empty); };
        IsVisibleChanged += (_,_) => Update(null,EventArgs.Empty);
    }

    void Add(Plate plate, double opacity)
    {
        var text = new TextBlock
        {
            Text = plate.ToString(), FontFamily = new FontFamily("Consolas"), FontSize = 12,
            LineHeight = 12, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            Opacity = opacity, RenderTransformOrigin = new Point(.5,.37),
            RenderTransform = new RotateTransform(), CacheMode = new BitmapCache()
        };
        TextOptions.SetTextFormattingMode(text, TextFormattingMode.Ideal);
        text.SetResourceReference(TextBlock.ForegroundProperty, "AngelInk");
        layers.Children.Add(text);
    }

    void Update(object? sender, EventArgs args)
    {
        bool run = host != null && host.WindowState != WindowState.Minimized && IsVisible &&
            SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (run == moving) return;
        moving = run;
        static DoubleAnimation Drift(double from, double to, double seconds) =>
            new(from, to, TimeSpan.FromSeconds(seconds))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
        layers.Children[0].BeginAnimation(OpacityProperty, run ? Drift(.45,.85,3.8) : null);
        for (int i = 1; i <= 2; i++)
            ((RotateTransform)layers.Children[i].RenderTransform).BeginAnimation(RotateTransform.AngleProperty,
                run ? Drift(0, i == 1 ? 4 : -4, 3.2) : null);
    }

    sealed class Plate
    {
        readonly char[] cells = new string(' ', WidthCells*HeightCells).ToCharArray();
        public void Dot(double x, double y, char glyph)
        {
            int column = WidthCells/2 + (int)Math.Round(x), row = (int)Math.Round(y);
            if ((uint)column < WidthCells && (uint)row < HeightCells)
                cells[row*WidthCells + column] = glyph;
        }
        public void Ring(double x, double y, double rx, double ry, char glyph)
        {
            for (double a = 0; a < Math.Tau; a += .018)
                Dot(x + rx*Math.Cos(a),y + ry*Math.Sin(a),glyph);
        }
        public override string ToString() => string.Join("\n", Enumerable.Range(0,HeightCells)
            .Select(row => new string(cells,row*WidthCells,WidthCells)));
    }
}
