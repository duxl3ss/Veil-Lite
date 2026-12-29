using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Veil.Windows.Tests;

internal static class ChoiceTests
{
    internal static void Run()
    {
        const string title = "Подтвердите установку один раз, чтобы включать TUN без запроса прав";
        var option = new CheckBox { Content = title, IsChecked = true };
        var custom = new CheckBox { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap } };
        var subscription = new RadioButton { Content = "Подписка", GroupName = "HttpRole", IsChecked = true };
        var proxy = new RadioButton { Content = "HTTP-прокси", GroupName = "HttpRole" };
        var form = new StackPanel { Width = 230, Children = { option, custom, subscription, proxy } };
        var window = new Window
        {
            Style = (Style)Application.Current.FindResource("Surface"),
            Content = form, FontSize = 17.5, Width = 280, SizeToContent = SizeToContent.Height,
            ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -20000, Left = -20000
        };
        Motion.SetEnabled(window, true);
        try
        {
            window.Show();
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var thumb = Part(option, "Thumb");
            var first = Part(subscription, "Dot");
            var second = Part(proxy, "Dot");
            bool AtRest() => thumb.RenderTransform.Value.OffsetX == 16 && first.Opacity == 1 && second.Opacity == 0;
            bool Animated() => thumb.RenderTransform.HasAnimatedProperties || first.HasAnimatedProperties || second.HasAnimatedProperties;
            Check(AtRest() && !Animated(), "Opening reflects stored values without a transition");
            Check(Part(custom, "Thumb").RenderTransform.Value.OffsetX == 0, "Unchecked thumb starts on the left");
            CheckLabel(option, title);
            CheckLabel(custom, title);

            // Exercise WPF's own toggle and selection patterns without taking desktop focus or capturing the mouse.
            foreach (Control control in form.Children)
                Check(control.IsTabStop && control.Focusable && control.FocusVisualStyle != null, "Keyboard focus affordance");
            var toggle = (IToggleProvider)new CheckBoxAutomationPeer(option).GetPattern(PatternInterface.Toggle)!;
            var chooseProxy = (ISelectionItemProvider)new RadioButtonAutomationPeer(proxy).GetPattern(PatternInterface.SelectionItem)!;
            var chooseSubscription = (ISelectionItemProvider)new RadioButtonAutomationPeer(subscription).GetPattern(PatternInterface.SelectionItem)!;
            Motion.SetEnabled(window, false);
            toggle.Toggle();
            chooseProxy.Select();
            Check(option.IsChecked == false && proxy.IsChecked == true && subscription.IsChecked == false,
                "Toggle and exclusive radio selection");
            Check(thumb.RenderTransform.Value.OffsetX == 0 && first.Opacity == 0 && second.Opacity == 1 && !Animated(),
                "Reduce motion updates the thumb and both dots immediately");

            Motion.SetEnabled(window, true);
            var originalSize = option.RenderSize;
            toggle.Toggle();
            chooseSubscription.Select();
            Check(thumb.RenderTransform.HasAnimatedProperties && first.HasAnimatedProperties && second.HasAnimatedProperties,
                "Visible choices animate when enabled");
            toggle.Toggle();
            chooseProxy.Select();
            toggle.Toggle();
            chooseSubscription.Select();
            Check(option.IsChecked == true && subscription.IsChecked == true && proxy.IsChecked == false,
                "Rapid reversals commit the last choice immediately");
            WaitUntil(AtRest);
            Check(option.RenderSize == originalSize, "Switch movement preserves layout");
            custom.IsEnabled = false;
            Check(custom.Opacity < option.Opacity, "A disabled choice is visually distinct");
        }
        finally { window.Close(); }
    }

    private static FrameworkElement Part(Control control, string name) =>
        control.Template.FindName(name, control) as FrameworkElement
        ?? throw new InvalidOperationException($"Missing {name} in {control.GetType().Name}");

    private static void CheckLabel(CheckBox box, string title)
    {
        var label = FindLabel(box) ?? throw new InvalidOperationException("Missing checkbox label");
        var edge = label.TranslatePoint(new Point(label.ActualWidth, label.ActualHeight), box);
        Check(label.Text == title && label.TextWrapping == TextWrapping.Wrap && label.TextTrimming == TextTrimming.None
              && label.ActualHeight > 2 * label.FontSize && edge.X <= box.ActualWidth + 1 && edge.Y <= box.ActualHeight + 1,
            "Long Russian labels wrap inside the control at 125% text size");
    }

    private static TextBlock? FindLabel(DependencyObject node)
    {
        if (node is TextBlock block) return block;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindLabel(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }

    private static void WaitUntil(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => frame.Continue = !done() && clock.ElapsedMilliseconds < 1500;
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
        Check(done(), "Rapid reversals settle at the selected values");
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Choice test failed: {scenario}");
    }
}
