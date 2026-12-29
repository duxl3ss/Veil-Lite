// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static Veil.Windows.Ui;

namespace Veil.Windows;

internal static class DialogMotion
{
    internal static void Enter(Window window, FrameworkElement content)
    {
        window.Loaded += (_, _) =>
        {
            if (Motion.GetEnabled(window)) Motion.Reveal(content, 4, .55, 165);
        };
    }

    internal static void Show(FrameworkElement element, bool visible)
    {
        var target = visible ? Visibility.Visible : Visibility.Collapsed;
        if (element.Visibility == target) return;
        element.Visibility = target;
        if (visible && element.IsLoaded && Motion.GetEnabled(element))
            Motion.Reveal(element, 3, .55, 140);
        else if (element.HasAnimatedProperties)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.RenderTransform = Transform.Identity;
        }
    }

    internal static void FadeIn(FrameworkElement element)
    {
        if (element.IsLoaded) element.BeginAnimation(UIElement.OpacityProperty,
            Motion.GetEnabled(element) ? Motion.Tween(.5, 1, 135) : null);
    }
}

// Keep the description visible when the app or Windows disables motion mid-operation.
internal sealed class DialogProgress : Grid
{
    private readonly RotateTransform rotation = new();
    private readonly TextBlock caption = Label("", 13, Ice);

    internal DialogProgress()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        ClipToBounds = true;
        VerticalAlignment = VerticalAlignment.Center;
        Visibility = Visibility.Collapsed;
        var icon = this.Put(Symbol("refresh", 16, Ice));
        icon.RenderTransformOrigin = new Point(.5, .5);
        icon.RenderTransform = rotation;
        this.Put(caption.Space(8), 1);
        AutomationProperties.SetLiveSetting(caption, AutomationLiveSetting.Polite);
    }

    internal void Start(string message)
    {
        caption.Text = message;
        DialogMotion.Show(this, true);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property != IsVisibleProperty && e.Property != Motion.EnabledProperty) return;
        rotation.BeginAnimation(RotateTransform.AngleProperty, IsVisible && Motion.GetEnabled(this)
            ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }
}
