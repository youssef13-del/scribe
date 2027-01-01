using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Scribe;

public partial class MainWindow
{
    internal sealed class CaptionSurface : Window
    {
        readonly MainWindow studio;
        readonly Border panel = new() { CornerRadius = new CornerRadius(1), Padding = new Thickness(14, 10, 14, 10) };
        readonly TextBlock words = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 3, 5, 5) };
        readonly TextBlock translatedWords = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, Margin = new Thickness(5,4,5,8), Visibility=Visibility.Collapsed };
        readonly TextBlock translationLabel = new() { Foreground=Brushes.LightGray, FontSize=12, Margin=new Thickness(5,4,5,0), Visibility=Visibility.Collapsed };
        readonly TextBlock time = new() { FontFamily = new FontFamily("Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Margin = new Thickness(5, 0, 8, 0) };
        readonly ScrollViewer view = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        readonly AngelArt miniArt = new() { Width=108, Margin=new Thickness(4),Visibility=Visibility.Collapsed };
        readonly Border artBox = new() { CornerRadius=new CornerRadius(1), Margin=new Thickness(7,0,0,0), Visibility=Visibility.Collapsed };
        bool mini;
        internal bool IsMini => mini;
        internal Visibility MiniArtworkVisibility => miniArt.Visibility;
        readonly Button pause, record;
        readonly Button pin;
        readonly ProgressBar meter;
        readonly Slider alpha = new() { Minimum = .15, Maximum = 1, Width = 64, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Background opacity" };
        void Paint()
        {
            var prefs = studio.viewPrefs;
            var stage = ((SolidColorBrush)studio.Resources["Stage"]).Color;
            panel.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(prefs.Alpha * 255),stage.R,stage.G,stage.B));
            words.Foreground=translatedWords.Foreground=time.Foreground=(Brush)studio.Resources["StageText"];
            translationLabel.Foreground=(Brush)studio.Resources["StageText"];
            words.FontSize = prefs.Size;
            words.LineHeight = prefs.Size * 1.35;
            translatedWords.FontSize = Math.Max(16,prefs.Size*.84);
            Topmost = prefs.Pin;
            pin.Content = Topmost ? "Unpin" : "Pin";
        }
        public CaptionSurface(MainWindow owner)
        {
            studio = owner;
            Title = "Scribe captions";
            FontFamily = new FontFamily("Segoe UI");
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            MinWidth = 510;
            MinHeight = 175;
            var area = SystemParameters.WorkArea;
            Width = Math.Min(790, area.Width);
            Height = Math.Min(205, area.Height);
            Left = area.Left + (area.Width - Width) / 2;
            Top = area.Bottom - Height - 32;
            WindowStartupLocation = WindowStartupLocation.Manual;
            var outer = new DockPanel();
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            DockPanel.SetDock(bar, Dock.Top);
            outer.Children.Add(bar);
            DockPanel.SetDock(tools, Dock.Right);
            bar.Children.Add(tools);
            bar.Children.Add(time);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(buttons, Dock.Bottom);
            outer.Children.Add(buttons);
            Button ActionButton(Panel holder, string text, string hint, Action action)
            {
                var b = new Button
                {
                    Content = text,
                    ToolTip = hint,
                    FontSize = 12,
                    Foreground = Brushes.White,
                    Background = (Brush)owner.Resources["RailField"],
                    FontFamily = new FontFamily("Consolas"),
                    Padding = new Thickness(8, 4, 8, 4),
                    BorderBrush = (Brush)owner.Resources["RailEdge"],
                    Margin = new Thickness(2, 0, 2, 0),
                    Style = (Style)owner.FindResource(typeof(Button))
                };
                AutomationProperties.SetName(b, hint);
                b.Click += (_, _) => action();
                holder.Children.Add(b);
                return b;
            }
            ActionButton(tools, "A−", "Decrease caption size", () => { studio.viewPrefs.Size = Math.Max(16, studio.viewPrefs.Size - 2); Paint(); });
            ActionButton(tools, "A+", "Increase caption size", () => { studio.viewPrefs.Size = Math.Min(48, studio.viewPrefs.Size + 2); Paint(); });
            AutomationProperties.SetName(alpha, "Background opacity");
            alpha.Value = owner.viewPrefs.Alpha;
            alpha.Margin = new Thickness(7, 0, 7, 0);
            alpha.ValueChanged += (_, _) => { studio.viewPrefs.Alpha = alpha.Value; Paint(); };
            tools.Children.Add(alpha);
            pin = ActionButton(tools, "Pin", "Keep captions on top", () => { studio.viewPrefs.Pin = !studio.viewPrefs.Pin; Paint(); });
            ActionButton(tools, "Studio", "Return to Scribe", () => { studio.RestoreStudio(); Close(); });
            ActionButton(tools, "×", "Close captions", Close);
            record = ActionButton(buttons, "Record", "Start or stop recording", studio.StudioRecord);
            pause = ActionButton(buttons, "Pause", "Pause or resume", () => studio.PauseClick(this, new RoutedEventArgs()));
            var details = new TextBlock { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            details.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Text") { Source = studio.State });
            meter=new ProgressBar { Width=72, Height=5, Minimum=0,Maximum=1,Background=(Brush)studio.Resources["RailEdge"],
                Foreground=(Brush)studio.Resources["Pale"],Margin=new Thickness(9,0,0,0),BorderThickness=new Thickness(0),VerticalAlignment=VerticalAlignment.Center };
            AutomationProperties.SetName(meter,"Live audio level");
            buttons.Children.Add(meter);
            buttons.Children.Add(details);
            var captionText = new StackPanel();
            captionText.Children.Add(words);
            captionText.Children.Add(translationLabel);
            captionText.Children.Add(translatedWords);
            view.Content = captionText;
            var body = new DockPanel();
            DockPanel.SetDock(artBox,Dock.Right);
            artBox.Child=miniArt;
            body.Children.Add(artBox);
            body.Children.Add(view);
            outer.Children.Add(body);
            panel.Child = outer;
            var layout = new Grid();
            layout.Children.Add(panel);
            var handle = new ResizeGrip { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 5, 5) };
            layout.Children.Add(handle);
            Content = layout;
            panel.MouseLeftButtonDown += (_, ev) =>
            {
                if (ev.LeftButton != MouseButtonState.Pressed || ev.Handled || tools.IsMouseOver || buttons.IsMouseOver)
                    return;
                try
                {
                    DragMove();
                    var bounds=SystemParameters.WorkArea;
                    if (Math.Abs(Left-bounds.Left)<16) Left=bounds.Left;
                    if (Math.Abs(Top-bounds.Top)<16) Top=bounds.Top;
                    if (Math.Abs(Left+Width-bounds.Right)<16) Left=bounds.Right-Width;
                    if (Math.Abs(Top+Height-bounds.Bottom)<16) Top=bounds.Bottom-Height;
                }
                catch (InvalidOperationException) { }
            };
            PreviewKeyDown += (_, ev) => { if (ev.Key == Key.Escape) Close(); };
            SizeChanged += (_, _) => view.ScrollToEnd();
            Paint();
            if (SystemParameters.ClientAreaAnimation)
                panel.BeginAnimation(OpacityProperty, Ease(0, 1, 155));
        }
        internal void SetCompact()
        {
            if (mini) return;
            mini=true;
            Title="Scribe mini recorder";
            var area=SystemParameters.WorkArea;
            Width=Math.Min(580,area.Width);
            Height=Math.Min(184,area.Height);
            panel.BorderBrush=(Brush)studio.Resources["RailEdge"]; panel.BorderThickness=new Thickness(1);
            Left=Math.Max(area.Left,area.Right-Width-18);
            Top=Math.Max(area.Top,area.Bottom-Height-18);
            Update();
        }
        public void Update()
        {
            var showArt = mini && studio.viewPrefs.ShowAngel;
            artBox.Visibility=miniArt.Visibility=ShowIf(showArt);
            if(showArt)
            {
                if(miniArt.Artwork != ArtCatalog.Normalize(studio.viewPrefs.Artwork)) miniArt.Artwork=ArtCatalog.Normalize(studio.viewPrefs.Artwork);
                if(miniArt.Motion != studio.viewPrefs.Motion) miniArt.Motion=studio.viewPrefs.Motion ?? new AngelMotion();
                if(!ReferenceEquals(miniArt.Resources["AngelInk"],studio.Resources["AngelInk"])) miniArt.Resources["AngelInk"]=studio.Resources["AngelInk"];
                miniArt.SetAudio(studio.job == null || studio.job.Paused ? 0 : studio.levels[^1]);
            }
            var runner = studio.job;
            meter.Visibility=ShowIf(runner!=null); meter.Value=studio.MiniLevel;
            string duration = studio.Timer.Text;
            if (time.Text != duration)
                time.Text = duration;
            record.Content = runner == null ? "Record" : runner.Stopped ? "Finishing" : "Stop & save";
            record.IsEnabled = studio.setup == null && runner?.Stopped != true;
            pause.Visibility = runner != null ? Visibility.Visible : Visibility.Collapsed;
            pause.Content = runner?.Paused == true ? "Resume" : "Pause";
            pause.IsEnabled = runner != null && !runner.Stopped;
            string preview = studio.draft;
            var entries = studio.current.Lines;
            var final = entries.Count > 0 ? entries[^1].Display : "";
            string next = preview.Length > 0 ? (final.Length == 0 ? preview : final + "\n" + preview) : final;
            if (next.Length == 0)
                next = runner == null ? SourceName(studio.SourceBox.SelectedIndex) : "Listening…";
            if(studio.HealthNotice.Visibility==Visibility.Visible) next=studio.HealthNotice.Text+"\n"+next;
            bool changed = words.Text != next;
            if (changed) words.Text = next;
            string translated = "", label = "";
            if (studio.current.Translate && entries.Count > 0)
            {
                int i = Math.Min(entries.Count-1,studio.nextTranslation-1);
                // Prefer the latest phrase if it was loaded from the saved cache.
                if (studio.current.Translations.ContainsKey(entries.Count-1)) i = entries.Count-1;
                for (int attempts = 0; i >= 0 && attempts < 64; i--, attempts++)
                {
                    var line = entries[i];
                    if (!studio.current.Translations.TryGetValue(i,out var value) || value.Source != line.Text) continue;
                    translated = value.Text;
                    translatedWords.FlowDirection = line.Rendering.Direction;
                    label = $"{SpeechName(studio.current.TargetLanguage)} · {line.Time}";
                    if (i < entries.Count-1) label += " · catching up";
                    break;
                }
                if (label.Length == 0) label = studio.translationFailed ? "Translation paused" : "Translating locally...";
            }
            if (translationLabel.Text != label || translatedWords.Text != translated)
            {
                translationLabel.Text=label;
                translatedWords.Text=translated;
                changed=true;
            }
            translationLabel.Visibility=ShowIf(label.Length>0);
            translatedWords.Visibility=ShowIf(translated.Length>0);
            if (changed) view.ScrollToEnd();
        }
    }
}
