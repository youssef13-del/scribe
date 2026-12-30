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
    sealed class CaptionSurface : Window
    {
        readonly MainWindow studio;
        readonly Border panel = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10, 14, 10) };
        readonly TextBlock words = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 3, 5, 5) };
        readonly TextBlock time = new() { FontFamily = new FontFamily("Consolas"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, Margin = new Thickness(5, 0, 8, 0) };
        readonly ScrollViewer view = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        readonly Button pause, record;
        readonly Button pin;
        readonly Slider alpha = new() { Minimum = .15, Maximum = 1, Width = 64, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Background opacity" };
        void Paint()
        {
            var prefs = studio.viewPrefs;
            panel.Background = new SolidColorBrush(Color.FromArgb((byte)Math.Round(prefs.Alpha * 255), 18, 28, 48));
            words.FontSize = prefs.Size;
            words.LineHeight = prefs.Size * 1.35;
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
                    Background = new SolidColorBrush(Color.FromArgb(200, 48, 65, 94)),
                    Padding = new Thickness(8, 4, 8, 4),
                    BorderBrush = Brushes.Transparent,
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
            buttons.Children.Add(details);
            view.Content = words;
            outer.Children.Add(view);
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
                }
                catch (InvalidOperationException) { }
            };
            PreviewKeyDown += (_, ev) => { if (ev.Key == Key.Escape) Close(); };
            SizeChanged += (_, _) => view.ScrollToEnd();
            Paint();
            if (SystemParameters.ClientAreaAnimation)
                panel.BeginAnimation(OpacityProperty, Ease(0, 1, 155));
        }
        public void Update()
        {
            var runner = studio.job;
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
                next = runner == null ? (studio.SourceBox.SelectedIndex == 1 ? "Microphone" : "Computer audio") : "Listening…";
            if (words.Text == next)
                return;
            words.Text = next;

            view.ScrollToEnd();
        }
    }
}
