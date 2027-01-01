using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace Scribe;

public partial class MainWindow
{
    static readonly string[][] Palettes =
    [
        ["#E1E4E7", "#0C0C0D", "#000000", "#EEEEEF", "#000000"],
        ["#55F6AD", "#0B1817", "#040F0F", "#73FFC0", "#0C1918"],
        ["#FFB347", "#21170B", "#130C04", "#FFD38A", "#1A1209"],
        ["#FF556B", "#210D13", "#11070D", "#FF96A1", "#1D0D13"],
        ["#EBEBE6", "#171717", "#080808", "#EDEDEB", "#141414"],
        ["#6BD9FF", "#0C1B27", "#03111D", "#A9E8FF", "#0A1723"],
        ["#A5CE38", "#102F15", "#09230C", "#BBE550", "#122D13"],
        ["#FF9BCB", "#241323", "#130912", "#FFB8D8", "#20101C"],
        ["#9AA5FF", "#101333", "#070A1C", "#BABDFF", "#0D1029"],
        ["#9E3059", "#211920", "#160F17", "#FFE2EB", "#FFFFFF"],
        ["#305DA9", "#131F32", "#081422", "#B6E7FF", "#C8DDFF"],
        ["#9B4820", "#251C19", "#180F0B", "#FFDC94", "#FFDFB8"],
        ["#525263", "#1C1C22", "#09090B", "#F8F8FF", "#D9D9D9"],
        ["#982D36", "#291519", "#120608", "#FF8491", "#FFD0D5"]
    ];

    static bool ValidHex(string? s) => s is { Length: 7 } && s[0] == '#' && s.Skip(1).All(Uri.IsHexDigit);
    string[] CurrentColors() => viewPrefs.Palette is { Length: 5 } p && p.All(ValidHex) ? p : Palettes[0];
    static Color ParseHex(string value) => (Color)ColorConverter.ConvertFromString(value);
    static Color Mix(Color a, Color b, double t)
    {
        byte MixByte(byte x, byte y) => (byte)Math.Round(x*(1-t)+y*t);
        return Color.FromRgb(MixByte(a.R,b.R), MixByte(a.G,b.G), MixByte(a.B,b.B));
    }

    static double Luma(Color c)
    {
        double Channel(double v) => v <= .04045 ? v/12.92 : Math.Pow((v+.055)/1.055,2.4);
        return .2126*Channel(c.R/255d)+.7152*Channel(c.G/255d)+.0722*Channel(c.B/255d);
    }

    static Color Readable(Color color, Color surface, double minimum = 4.5)
    {
        double bg = Luma(surface);
        var end = bg > .179 ? Colors.Black : Colors.White;
        for (int i = 0; i < 20; i++)
        {
            var trial = Mix(color,end,i*.05);
            double fg = Luma(trial);
            if ((Math.Max(bg,fg)+.05)/(Math.Min(bg,fg)+.05) >= minimum) return trial;
        }
        return end;
    }

    void ApplyPalette(bool dark)
    {
        var c = CurrentColors().Select(ParseHex).ToArray();
        var accent = c[0];
        var rail = Readable(c[1],Colors.White,12);
        var stage = c[2];
        var art = Readable(c[3],stage,3);
        var paper = dark && Luma(c[4]) < .06 ? c[4] : dark ? Mix(Color.FromRgb(14,14,18),c[4],.085) : Mix(Colors.White,c[4],.19);
        var ink = dark ? Mix(Colors.White,art,.1) : Color.FromRgb(34,31,36);
        void Set(string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            Resources[key] = brush;
        }
        Set("Paper",paper);
        Set("Ink",ink);
        Set("HighlightBrush",dark ? Color.FromRgb(89,71,33) : Color.FromRgb(255,242,189));
        Set("StarBrush",dark ? Color.FromRgb(255,215,135) : Color.FromRgb(135,86,0));
        Set("Muted",Mix(ink,paper,.32));
        Set("ClockInk",Readable(ink,paper,7));
        Set("Edge",Mix(paper,ink,.16));
        Set("Hover",Mix(paper,accent,dark ? .12 : .055));
        Set("Selection",Mix(paper,accent,dark ? .27 : .15));
        Set("Accent",Readable(accent,Colors.White));
        Set("Link",Readable(accent,paper,5.5));
        Set("Rail",rail);
        Set("RailField",Mix(rail,Colors.White,.055));
        Set("RailEdge",Mix(rail,Colors.White,.19));
        Set("Stage",stage);
        Set("StageText",Readable(c[3],stage,7));
        Set("AngelInk",art);
        Set("Pale",Readable(accent,rail,6));
        Set("PaleText",Readable(Colors.Black,Readable(accent,rail,6)));
        ArcadeSky.InvalidateVisual();
        Watermark.Resources["AngelInk"] = new SolidColorBrush(Readable(art,paper));
    }

    internal Window ColorEditor()
    {
        var dialog = new Window { Title = "Customize colors", Width = 410, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, FontFamily = FontFamily, FontSize = 14 };
        if (IsLoaded) dialog.Owner = this;
        ThemeDialog(dialog);
        var original = viewPrefs.Palette;
        string[] values = [..CurrentColors()];
        var panel = new StackPanel { Margin = new Thickness(20) };
        dialog.Content = new ScrollViewer { Background = dialog.Background, Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Max(260,SystemParameters.WorkArea.Height-70) };
        var preview = new Border { Height = 148, CornerRadius = new CornerRadius(7), Padding = new Thickness(6),
            Child = new AngelArt(), Margin = new Thickness(0,0,0,12) };
        panel.Children.Add(preview);
        ComboBox Choice(string name, string[] items)
        {
            var combo = new ComboBox { ItemsSource = items, SelectedIndex = 0, Margin = new Thickness(0,0,0,10) };
            AutomationProperties.SetName(combo,name);
            panel.Children.Add(combo);
            return combo;
        }
        var presets = Choice("Palette", ["Custom palette", "Black", "Phosphor", "Amber Terminal", "Blood Moon", "Ghost", "Ice", "Game Boy", "Sakura", "Midnight", "Rose", "Glacier", "Copper", "Monochrome", "Crimson"]);
        var part = Choice("Edit color", ["Buttons and highlights", "Sidebar", "Artwork background", "Artwork ink", "Workspace tint"]);
        var line = new DockPanel();
        var chip = new Border { Width = 46, CornerRadius = new CornerRadius(4), Margin = new Thickness(0,0,10,0) };
        var hex = new TextBox { MaxLength = 7, FontFamily = new FontFamily("Consolas"), FontSize = 16 };
        AutomationProperties.SetName(hex,"Hex color");
        line.Children.Add(chip);
        line.Children.Add(hex);
        panel.Children.Add(line);
        var bars = new List<Slider>();
        foreach (var name in new[] { "Red", "Green", "Blue" })
        {
            var row = new DockPanel { Margin = new Thickness(0,10,0,0) };
            row.Children.Add(new TextBlock { Text = name, Width = 60 });
            var bar = new Slider { Maximum = 255, TickFrequency = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
            AutomationProperties.SetName(bar,name);
            row.Children.Add(bar);
            bars.Add(bar);
            panel.Children.Add(row);
        }
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,12), Foreground = (Brush)Resources["Muted"] };
        panel.Children.Add(hint);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        panel.Children.Add(actions);
        var reset = new Button { Content = "Reset" };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Margin = new Thickness(8,0,8,0) };
        var save = new Button { Content = "Save", IsDefault = true, Background = (Brush)Resources["Accent"], Foreground = Brushes.White };
        actions.Children.Add(reset);
        actions.Children.Add(cancel);
        actions.Children.Add(save);
        bool updating = false, committed = false;
        void ShowColor(bool apply)
        {
            updating = true;
            var value = values[part.SelectedIndex];
            var color = ParseHex(value);
            if (apply)
            {
                viewPrefs.Palette = values;
                ApplyStudioTheme();
            }
            preview.Background = (Brush)Resources["Stage"];
            preview.Resources["AngelInk"] = Resources["AngelInk"];
            chip.Background = new SolidColorBrush(color);
            if (hex.Text != value) hex.Text = value;
            bars[0].Value = color.R;
            bars[1].Value = color.G;
            bars[2].Value = color.B;
            save.IsEnabled = true;
            hint.Text = part.SelectedIndex == 4 ? "The tint blends with your light or dark theme." : "Scribe adjusts shades for readability. The sidebar stays dark.";
            updating = false;
        }
        void Change(string value)
        {
            values[part.SelectedIndex] = value;
            presets.SelectedIndex = 0;
            ShowColor(true);
        }
        presets.SelectedIndex = Array.FindIndex(Palettes,p => p.SequenceEqual(values))+1;
        presets.SelectionChanged += (_,_) =>
        {
            if (presets.SelectedIndex < 1) return;
            values = [..Palettes[presets.SelectedIndex-1]];
            ShowColor(true);
        };
        part.SelectionChanged += (_,_) => ShowColor(false);
        hex.TextChanged += (_,_) =>
        {
            if (updating) return;
            var value = hex.Text.StartsWith('#') ? hex.Text : "#" + hex.Text;
            if (ValidHex(value)) Change(value);
            else
            {
                save.IsEnabled = false;
                hint.Text = "Enter six hex digits, for example #B6E7FF.";
            }
        };
        foreach (var bar in bars)
            bar.ValueChanged += (_,_) =>
            {
                if (!updating) Change("#"+string.Concat(bars.Select(b => ((int)b.Value).ToString("X2"))));
            };
        reset.Click += (_,_) =>
        {
            values = [..Palettes[0]];
            presets.SelectedIndex = 1;
            ShowColor(true);
        };
        save.Click += (_,_) =>
        {
            committed = true;
            SaveViewPrefs();
            dialog.DialogResult = true;
        };
        dialog.Closed += (_,_) =>
        {
            if (committed) return;
            viewPrefs.Palette = original;
            ApplyStudioTheme();
        };
        ShowColor(false);
        return dialog;
    }
}
