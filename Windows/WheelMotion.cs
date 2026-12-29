// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Veil.Windows;

// Keep WPF's pixel virtualization and scrollbar position in sync at every frame.
// Accumulate wheel ticks into a single destination, without queuing animations.
internal sealed class WheelMotion
{
    readonly ScrollViewer viewer;
    double position, destination;
    TimeSpan? previous;
    bool running;

    internal WheelMotion(ScrollViewer viewer)
    {
        this.viewer = viewer;
        viewer.PreviewMouseWheel += Wheel;
        viewer.PreviewMouseDown += (_, _) => Stop();
        viewer.PreviewKeyDown += (_, _) => Stop();
        viewer.IsVisibleChanged += (_, _) => Stop();
        viewer.Unloaded += (_, _) => Stop();
    }

    void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || !Motion.GetEnabled(viewer) || viewer.ScrollableHeight <= 0 ||
            Keyboard.Modifiers != ModifierKeys.None || e.Delta == 0) return;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0) return;
        // A nested multiline editor should retain its native scrolling.
        for (var item = e.OriginalSource as Visual; item != null && item != viewer;
             item = VisualTreeHelper.GetParent(item) as Visual)
            if (item is ScrollViewer { ScrollableHeight: > 0 }) return;

        if (!running) position = destination = viewer.VerticalOffset;
        double step = lines < 0 ? viewer.ViewportHeight : Math.Min(lines * 28d, viewer.ViewportHeight);
        double change = -e.Delta * step / Mouse.MouseWheelDeltaForOneLine;
        // Reversing the wheel changes direction immediately, even in a long flick.
        if (change * (destination - position) < 0) destination = position;
        destination = Math.Clamp(destination + change, 0, viewer.ScrollableHeight);
        e.Handled = true;
        if (running || position == destination) return;
        running = true;
        CompositionTarget.Rendering += Step;
    }

    void Step(object? sender, EventArgs e)
    {
        if (!viewer.IsVisible || !Motion.GetEnabled(viewer)) { Stop(); return; }
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = previous is { } before ? Math.Clamp((now - before).TotalSeconds, 0, .04) : 1d / 90;
        previous = now;
        destination = Math.Min(destination, viewer.ScrollableHeight);
        position += (destination - position) * (1 - Math.Exp(-dt * 22));
        if (Math.Abs(destination - position) < .5) { position = destination; Stop(); }
        viewer.ScrollToVerticalOffset(position);
    }

    internal void Stop()
    {
        if (running) CompositionTarget.Rendering -= Step;
        running = false;
        previous = null;
    }
}
