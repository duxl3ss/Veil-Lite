// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Media;

namespace Veil.Windows;

public static class ChoiceMotion
{
    public static readonly DependencyProperty OffsetProperty = DependencyProperty.RegisterAttached(
        "Offset", typeof(double), typeof(ChoiceMotion), new PropertyMetadata(0d, OffsetChanged));
    public static double GetOffset(DependencyObject target) => (double)target.GetValue(OffsetProperty);
    public static void SetOffset(DependencyObject target, double value) => target.SetValue(OffsetProperty, value);

    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(bool), typeof(ChoiceMotion), new PropertyMetadata(false, ShownChanged));
    public static bool GetShown(DependencyObject target) => (bool)target.GetValue(ShownProperty);
    public static void SetShown(DependencyObject target, bool value) => target.SetValue(ShownProperty, value);

    // Apply the stored value before the first frame. A reversal starts at the current rendered value.
    private static bool Animate(FrameworkElement part) =>
        part.IsLoaded && part.IsVisible && Motion.GetEnabled(part);

    private static void OffsetChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var thumb = (FrameworkElement)target;
        var shift = thumb.RenderTransform as TranslateTransform ?? new TranslateTransform();
        double from = shift.X, to = (double)args.NewValue;
        shift.X = to;
        thumb.RenderTransform = shift;
        shift.BeginAnimation(TranslateTransform.XProperty, Animate(thumb) ? Motion.Tween(from, to, 155) : null);
    }

    private static void ShownChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var dot = (FrameworkElement)target;
        double from = dot.Opacity, to = (bool)args.NewValue ? 1 : 0;
        dot.Opacity = to;
        dot.BeginAnimation(UIElement.OpacityProperty, Animate(dot) ? Motion.Tween(from, to, 115) : null);
    }
}
