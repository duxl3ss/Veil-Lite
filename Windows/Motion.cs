// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Veil.Windows;

// A single inherited preference keeps feedback consistent across virtualized rows
// and controls created by templates. Focus and selection remain visible without it.
public static class Motion
{
    static readonly CubicEase Ease = new() { EasingMode = EasingMode.EaseOut };

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(Motion), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));
    public static bool GetEnabled(DependencyObject target) => (bool)target.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject target, bool value) => target.SetValue(EnabledProperty, value);

    // Owned dialogs and popups have separate visual trees.
    internal static void Follow(FrameworkElement child, FrameworkElement owner) =>
        child.SetBinding(EnabledProperty, new Binding { Source = owner, Path = new PropertyPath(EnabledProperty) });

    public static readonly DependencyProperty HoveredProperty = DependencyProperty.RegisterAttached(
        "Hovered", typeof(bool), typeof(Motion), new PropertyMetadata(false, HoverChanged));
    public static bool GetHovered(DependencyObject target) => (bool)target.GetValue(HoveredProperty);
    public static void SetHovered(DependencyObject target, bool value) => target.SetValue(HoveredProperty, value);

    public static readonly DependencyProperty PressedProperty = DependencyProperty.RegisterAttached(
        "Pressed", typeof(bool), typeof(Motion), new PropertyMetadata(false, PressChanged));
    public static bool GetPressed(DependencyObject target) => (bool)target.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject target, bool value) => target.SetValue(PressedProperty, value);

    internal static DoubleAnimation Tween(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds)) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };

    internal static void Tint(DependencyObject target, DependencyProperty property, SolidColorBrush color)
    {
        if (target.GetValue(property) is not SolidColorBrush previous || !GetEnabled(target))
        {
            target.SetCurrentValue(property, color);
            return;
        }
        if (previous.GetAnimationBaseValue(SolidColorBrush.ColorProperty).Equals(color.Color)) return;
        var ink = new SolidColorBrush(color.Color);
        target.SetCurrentValue(property, ink);
        ink.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(previous.Color, color.Color,
            TimeSpan.FromMilliseconds(215))
        { EasingFunction = Ease, FillBehavior = FillBehavior.Stop });
    }

    internal static void Grow(UIElement item, double start = .72, int duration = 165)
    {
        item.RenderTransformOrigin = new Point(.5, .5);
        var scale = new ScaleTransform();
        item.RenderTransform = scale;
        var tween = Tween(start, 1, duration);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, tween);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, tween);
    }

    internal static void Turn(UIElement item, double degrees, int duration = 190)
    {
        var angle = new RotateTransform();
        item.RenderTransformOrigin = new Point(.5, .5);
        item.RenderTransform = angle;
        angle.BeginAnimation(RotateTransform.AngleProperty, Tween(degrees, 0, duration));
    }

    static void HoverChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var layer = (UIElement)target;
        var from = layer.Opacity;
        double to = (bool)args.NewValue ? 1 : 0;
        layer.Opacity = to;
        layer.BeginAnimation(UIElement.OpacityProperty, GetEnabled(layer) ? Tween(from, to, 115) : null);
    }

    static void PressChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var layer = (FrameworkElement)target;
        if (!GetEnabled(layer)) { layer.RenderTransform = Transform.Identity; return; }
        var scale = layer.RenderTransform as ScaleTransform ?? new ScaleTransform();
        layer.RenderTransform = scale;
        bool pressed = (bool)args.NewValue;
        // Limit travel to a single pixel per edge, even on a full-width server row.
        double x = pressed ? 1 - Math.Min(.04, 2 / Math.Max(1, layer.ActualWidth)) : 1;
        double y = pressed ? .96 : 1;
        int duration = pressed ? 75 : 155;
        var sx = Tween(scale.ScaleX, x, duration);
        var sy = Tween(scale.ScaleY, y, duration);
        scale.ScaleX = x;
        scale.ScaleY = y;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
    }

    internal static void Reveal(UIElement target, double offset = 5, double opacity = .35, int duration = 180)
    {
        var shift = new TranslateTransform();
        target.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.YProperty, Tween(offset, 0, duration));
        target.BeginAnimation(UIElement.OpacityProperty, Tween(opacity, 1, duration));
    }
}
