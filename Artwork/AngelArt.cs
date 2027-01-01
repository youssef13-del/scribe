using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.ComponentModel;

namespace Scribe;

public sealed record AngelMotion(bool Enabled = true, bool Wings = true, bool Floating = true,
    bool Hair = true, bool Halo = true, bool Particles = true, bool Audio = true,
    bool Shimmer = true, double Speed = 1, double Intensity = .8, int Fps = 30)
{
    internal double Rate => double.IsFinite(Speed) ? Math.Clamp(Speed,.25,2) : 1;
    internal double Strength => double.IsFinite(Intensity) ? Math.Clamp(Intensity,0,1) : .8;
}

public sealed partial class AngelArt : Viewbox
{
    internal const int Columns = 575, Rows = 329;
    const int Pad = 40;
    static readonly Dictionary<string,BitmapSource[]> ArtCache = new(StringComparer.Ordinal);
    static BitmapSource[] ArtLayers(string id)
    {
        if (!ArtCache.TryGetValue(id,out var layers)) ArtCache[id]=layers=Render(id);
        return layers;
    }
    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.Register(nameof(Artwork),
        typeof(string),typeof(AngelArt),new PropertyMetadata("angel",(d,_)=>((AngelArt)d).ApplyArtwork()));
    public string Artwork { get => (string)GetValue(ArtworkProperty); set => SetValue(ArtworkProperty,value); }
    string ArtId => ArtCatalog.Normalize(Artwork);
    static readonly int[] Left = [51,48,50,58,54,52,51,50,50,50,49,49,48,47,47,48,49,49,48,47,46,45,44,43,42,41,40,41,42,43,44,46,46,45,43,41,40,40,40,40,40,40,40,40,41,40,48];
    static readonly int[] Right = [63,67,63,58,62,64,65,66,66,67,69,70,73,77,82,86,89,91,92,92,89,89,89,87,84,82,69,71,73,76,80,84,88,91,93,94,95,95,94,93,90,81,77,65,60,54,49];
    public static readonly DependencyProperty MotionProperty = DependencyProperty.Register(nameof(Motion),
        typeof(AngelMotion), typeof(AngelArt), new PropertyMetadata(new AngelMotion(), (d,_) => ((AngelArt)d).Update()));
    public AngelMotion Motion { get => (AngelMotion)GetValue(MotionProperty); set => SetValue(MotionProperty,value); }

    readonly Canvas scene = new() { Width = Columns+2*Pad, Height = Rows+2*Pad, ClipToBounds = true };
    readonly Canvas figure = new() { Width = Columns, Height = Rows };
    readonly TranslateTransform lift = new();
    readonly ScaleTransform breath = new(1,1,Columns/2,Rows*.6);
    readonly RotateTransform leftWing = new(0,225,140), rightWing = new(0,365,140);
    readonly SkewTransform hair = new(0,0,335,83);
    readonly ScaleTransform halo = new(1,1,Columns/2,12);
    readonly RotateTransform turn = new(0,Columns/2,Rows/2);
    readonly ScaleTransform leftFold = new(1,1,225,140), rightFold = new(1,1,365,140);
    readonly ScaleTransform bell = new(1,1,Columns/2,120);
    readonly Border[] plates = new Border[5];
    readonly TextBlock[] dust = new TextBlock[12];
    readonly TranslateTransform[] drift = new TranslateTransform[12];
    readonly DispatcherTimer timer;
    readonly Stopwatch clock = new();
    Window? host;
    double audio, envelope;
    internal double LeftAngle => leftWing.Angle;
    internal double RightAngle => rightWing.Angle;
    internal double LiftOffset => lift.Y;
    internal double HairAngle => hair.AngleX;
    internal double HaloScale => halo.ScaleX;
    internal bool ParticlesVisible => dust[0].Visibility == Visibility.Visible;
    internal bool Running => timer.IsEnabled;

    public AngelArt()
    {
        IsHitTestVisible = false;
        SetResourceReference(MotionProperty,"AngelMotion");
        SetResourceReference(ArtworkProperty,"SelectedArtwork");
        Stretch = Stretch.Uniform;
        Child = scene;
        Canvas.SetLeft(figure,Pad);
        Canvas.SetTop(figure,Pad);
        scene.Children.Add(figure);
        var transforms = new TransformGroup();
        transforms.Children.Add(breath);
        transforms.Children.Add(turn);
        transforms.Children.Add(lift);
        figure.RenderTransform = transforms;
        for (int i = 0; i < plates.Length; i++)
        {
            var plate = new Border { Width=Columns, Height=Rows, OpacityMask=new ImageBrush(ArtLayers(ArtId)[i]) };
            plate.SetResourceReference(Border.BackgroundProperty,"AngelInk");
            RenderOptions.SetBitmapScalingMode(plate,BitmapScalingMode.HighQuality);
            plates[i] = plate;
            figure.Children.Add(plate);
        }
        var left=new TransformGroup(); left.Children.Add(leftFold);left.Children.Add(leftWing); plates[0].RenderTransform=left;
        var right=new TransformGroup(); right.Children.Add(rightFold);right.Children.Add(rightWing); plates[1].RenderTransform=right;
        plates[2].RenderTransform=bell;
        plates[3].RenderTransform = hair;
        plates[4].RenderTransform = halo;
        for (int i = 0; i < dust.Length; i++)
        {
            var star = new TextBlock { Text = i%4==0 ? "+" : i%3==0 ? ":" : ".", FontFamily=new FontFamily("Consolas"), FontSize=14 };
            star.SetResourceReference(TextBlock.ForegroundProperty,"AngelInk");
            star.RenderTransform = drift[i] = new TranslateTransform();
            star.Visibility = Visibility.Collapsed;
            dust[i] = star;
            scene.Children.Add(star);
        }
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(42) };
        timer.Tick += (_,_) => Pose(clock.Elapsed.TotalSeconds, audio);
        ApplyArtwork();
        Loaded += (_,_) =>
        {
            host = Window.GetWindow(this);
            if (host != null) host.StateChanged += HostChanged;
            SystemParameters.StaticPropertyChanged += SystemChanged;
            Update();
        };
        Unloaded += (_,_) =>
        {
            if (host != null) host.StateChanged -= HostChanged;
            SystemParameters.StaticPropertyChanged -= SystemChanged;
            host = null;
            Update();
        };
        IsVisibleChanged += (_,_) => Update();
    }
    void ApplyArtwork()
    {
        if (plates == null || plates[0] == null || timer == null) return;
        var id = ArtId;
        var masks = ArtLayers(id);
        for (int i=0;i<plates.Length;i++) plates[i].OpacityMask=new ImageBrush(masks[i]);
        leftWing.CenterX=id=="koi" ? 325 : id=="moth" ? 275 : id=="raven" ? 275 : 225;
        rightWing.CenterX=id=="koi" ? 255 : id=="moth" ? 300 : id=="raven" ? 330 : 365;
        leftWing.CenterY=id=="koi" ? 98 : id=="moth" ? 91 : 140;
        rightWing.CenterY=id=="koi" ? 231 : id=="moth" ? 91 : 140;
        halo.CenterY=id=="angel" ? 12 : 161;
        hair.CenterY=id=="jelly" ? 120 : id=="rose" ? 180 : id=="kitsune" ? 240 : 83;
        leftFold.CenterX=leftWing.CenterX;leftFold.CenterY=leftWing.CenterY;
        rightFold.CenterX=rightWing.CenterX;rightFold.CenterY=rightWing.CenterY;
        blinkIndex=0;
        Pose(0,0,true);
        Update();
    }
    void HostChanged(object? s, EventArgs e) => Update();
    void SystemChanged(object? s, PropertyChangedEventArgs e) => Update();
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == OpacityProperty || e.Property == ActualWidthProperty) Update();
    }
    internal void SetAudio(double level) => audio = double.IsFinite(level) ? Math.Clamp(level,0,1) : 0;

    void Update()
    {
        if (timer == null) return;
        bool run = host != null && host.WindowState != WindowState.Minimized && IsVisible && Opacity > .1 &&
            Motion.Enabled && Motion.Strength > 0 && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if (run)
        {
            timer.Interval = TimeSpan.FromSeconds(1d / (ActualWidth < 160 ? 15 : Math.Clamp(Motion.Fps,15,60)));
            if (!timer.IsEnabled) { clock.Restart(); timer.Start(); }
        }
        else
        {
            timer.Stop();
            clock.Reset();
            envelope = 0;
            Pose(0,0,true);
        }
    }

    internal void Pose(double seconds, double signal, bool rest = false)
    {
        var m = Motion;
        double a = !rest && m.Enabled ? m.Strength : 0;
        double t = seconds*m.Rate;
        envelope += (Math.Clamp(signal,0,1)-envelope)*.18;
        double pulse = m.Audio ? envelope : 0;
        var id = ArtId;
        bool winged = id is "angel" or "moth" or "raven";
        double range = id is "angel" ? 5 : id=="moth" ? 7 : id=="raven" ? 5 : 0;
        double wing = m.Wings ? a*(Math.Sin(t*1.7)*range + (range>0 ? pulse*7 : 0)) : m.Audio && range>0 ? a*pulse*7 : 0;
        leftWing.Angle = wing;
        rightWing.Angle = -wing;
        lift.Y = m.Floating ? Math.Sin(t*1.28)*8*a : 0;
        breath.ScaleY = 1 + (m.Floating ? Math.Sin(t*1.8)*.012*a : 0) + (!winged && m.Audio ? pulse*.035*a : 0);
        breath.ScaleX = 1 + (m.Floating ? Math.Sin(t*1.8)*.006*a : 0) + (!winged && m.Audio ? pulse*.035*a : 0);
        hair.AngleX = m.Hair ? Math.Sin(t*1.65-.4)*(id is "jelly" or "angel" or "raven" ? 3.5 : 1.2)*a : 0;
        halo.ScaleX = halo.ScaleY = 1+(m.Halo ? (Math.Sin(t*2)*.075+pulse*.09)*a : 0);
        plates[4].Opacity = 1-(m.Halo ? (.5+.5*Math.Sin(t*2))*.25*a : 0);
        for (int i = 0; i < 4; i++)
            plates[i].Opacity = 1-(m.Shimmer ? (.5+.5*Math.Sin(t*1.5-i*.85))*.19*a : 0);
        PoseSubject(id,t,a,pulse,m,rest);
        for (int i = 0; i < dust.Length; i++)
        {
            bool show = (id=="hourglass" ? m.Hair : m.Particles) && a > 0 && ActualWidth >= 160;
            dust[i].Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) continue;
            double phase = (t*.09 + i*.137)%1;
            if(id=="hourglass")
            {
                phase=(t*.9+i*.19)%1;
                drift[i].X=Pad+Columns*.5+(i%3-1)*2;
                drift[i].Y=Pad+Rows*.48+phase*Rows*.20;
                dust[i].Opacity=Math.Sin(phase*Math.PI)*a;
            }
            else
            {
                drift[i].X = (i%2==0 ? 17 : scene.Width-85) + (i*29%62) + Math.Sin(t*.75+i)*14*a;
                drift[i].Y = 24 + (1-phase)*(scene.Height-48);
                dust[i].Opacity = Math.Sin(phase*Math.PI)*.65*a;
            }
        }
    }

    static BitmapSource[] Render(string id,int blink=0)
    {
        bool angel = id == "angel";
        using var stream = typeof(AngelArt).Assembly.GetManifestResourceStream(angel ? "Scribe.Angel.tones" : $"Scribe.Gallery.{id}.tones")
            ?? throw new InvalidDataException("Missing angel engraving.");
        using var reader = new StreamReader(stream, Encoding.ASCII);
        const int stride = Columns * 4;
        var masks = Enumerable.Range(0,5).Select(_ => new byte[stride*Rows]).ToArray();
        var art=new string[Rows/7];
        for(int y=0;y<art.Length;y++) art[y]=reader.ReadLine() ?? throw new InvalidDataException("Missing sprite row.");
        if(id=="eye" && blink>0) art=BlinkRows(art,blink);
        for (int rowIndex=0; rowIndex<Rows/7;rowIndex++)
        {
            var row = art[rowIndex];
            if (!angel && row.Length != 230) throw new InvalidDataException("Invalid gallery art row.");
            for (int c=0;c<(angel ? row.Length : 115);c++)
            {
                int glyph = row[c] switch
                {
                    ' ' => 0, '.' => 0b000_000_000_010_000,
                    ':' => 0b000_010_000_010_000, '+' => 0b000_010_111_010_000,
                    '*' => 0b000_101_010_101_000, '=' => 0b000_111_000_111_000,
                    '/' => 0b001_001_010_100_100, '\\' => 0b100_100_010_001_001,
                    '|' => 0b010_010_010_010_010, '<' => 0b001_010_100_010_001,
                    '_' => 0b000_000_000_000_111,
                    '-' => 0b000_000_111_000_000,
                    'x' => 0b000_101_010_101_000,
                    'O' => 0b111_101_101_101_111,
                    '%' => 0b101_001_010_100_101,
                    '#' => 0b101_111_101_111_101, '@' => 0b111_111_111_111_111,
                    _ => throw new InvalidDataException("Unknown sprite character.")
                };
                int layer = !angel ? row[c+115]-'0' : c<Left[rowIndex] ? 0 : c>Right[rowIndex] ? 1 :
                    rowIndex<3 ? 4 : rowIndex is >=12 and <=24 && c>=Math.Max(68,Right[rowIndex]-15) ? 3 : 2;
                byte alpha = row[c] switch { '#' => angel ? (byte)158 : (byte)215, '*' => angel ? (byte)114 : (byte)175, _ => 255 };
                for (int j=0;j<5;j++)
                for (int i=0;i<3;i++)
                {
                    if ((glyph & (1 << (14-j*3-i))) == 0) continue;
                    int pos = (rowIndex*7+j+1)*stride+(c*5+i+1)*4;
                    masks[layer].AsSpan(pos,4).Fill(alpha);
                }
            }
        }
        return masks.Select(mask =>
        {
            var bitmap = BitmapSource.Create(Columns,Rows,96,96,PixelFormats.Pbgra32,null,mask,stride);
            bitmap.Freeze();
            return bitmap;
        }).ToArray();
    }
}

