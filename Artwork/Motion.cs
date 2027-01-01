using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Scribe;

public partial class MainWindow
{
    bool shelfHidden, indicatorOn;

    static DoubleAnimation Ease(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    void StartMotion(object sender, RoutedEventArgs args)
    {
        Loaded -= StartMotion;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.B || Keyboard.Modifiers != ModifierKeys.Control)
                return;
            e.Handled = true;
            if (!e.IsRepeat)
                ToggleShelf(ShelfButton, e);
        };
        foreach (var toggle in new[] { KeepAudio, Follow })
        {
            toggle.Checked += AnimateToggle;
            toggle.Unchecked += AnimateToggle;
        }
        timer.Tick += (_, _) =>
        {
            bool active = job != null && !job.Paused && !job.Stopped && job.Elapsed > 0 && !importing;
            bool pulse = active && SystemParameters.ClientAreaAnimation && WindowState != WindowState.Minimized;
            LiveDot.Visibility = ShowIf(active);
            if (pulse == indicatorOn)
                return;
            indicatorOn = pulse;
            LiveDot.BeginAnimation(OpacityProperty, pulse ? new DoubleAnimation(1, .32, TimeSpan.FromMilliseconds(850))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            } : null);
        };
    }

    void ToggleShelf(object sender, RoutedEventArgs e)
    {
        shelfHidden = !shelfHidden;
        if (Shelf.IsKeyboardFocusWithin)
            ShelfButton.Focus();
        Shelf.IsEnabled = !shelfHidden;
        ShelfButton.ToolTip = shelfHidden ? "Show library (Ctrl+B)" : "Hide library (Ctrl+B)";
        ShelfSymbol.Visibility = ShowIf(!shelfHidden);
        var start = Shelf.Width;
        var end = shelfHidden ? 0 : ShelfBody.Width;
        Shelf.Width = end;
        Shelf.BeginAnimation(WidthProperty, SystemParameters.ClientAreaAnimation ? Ease(start, end, 210) : null);
    }

    static void AnimateToggle(object sender, RoutedEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || sender is not CheckBox toggle || !toggle.IsVisible ||
            toggle.Template.FindName("knob", toggle) is not FrameworkElement knob)
            return;
        var slide = new TranslateTransform();
        knob.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.XProperty, Ease(toggle.IsChecked == true ? -13 : 13, 0, 150));
    }
}
