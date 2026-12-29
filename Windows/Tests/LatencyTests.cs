using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Veil.Windows.Tests;

public static class LatencyTests
{
    public static void Run()
    {
        Verify(true, 0, false, "0 мс", "#71DFA9", 4);
        Verify(true, 149, false, "149 мс", "#71DFA9", 4);
        Verify(true, 150, false, "150 мс", "#F3C563", 3);
        Verify(true, 349, false, "349 мс", "#F3C563", 3);
        Verify(true, 350, false, "350 мс", "#FF868C", 1);
        Verify(true, 1000, false, "1000 мс", "#FF868C", 1, compact: true);
        Verify(false, null, false, "—", "#91959F", 0);
        Verify(true, null, false, "н/д", "#91959F", 0);
        Verify(true, 42, true, "…", "#91D4FF", 4);
    }

    private static void Verify(bool measured, int? ms, bool pending, string expected, string hex, int level, bool compact = false)
    {
        var indicator = (StackPanel)LatencyIndicator.Create(measured, ms, pending, compact, animate: false, fresh: true);
        var bars = ((StackPanel)indicator.Children[0]).Children.Cast<Border>().ToArray();
        var value = (TextBlock)indicator.Children[1];
        var color = (Color)ColorConverter.ConvertFromString(hex);
        indicator.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (indicator.DesiredSize.Width > (compact ? 75 : 94) || value.Text != expected ||
            value.TextAlignment != TextAlignment.Right || ((SolidColorBrush)value.Foreground).Color != color ||
            Typography.GetNumeralAlignment(value) != FontNumeralAlignment.Tabular)
            throw new Exception($"Latency value or layout: {expected}");
        if (bars.Length != 4 || bars.Where((bar, i) => (((SolidColorBrush)bar.Background).Color == color) != (i < level)
            || bar.VerticalAlignment != VerticalAlignment.Bottom || bar.HasAnimatedProperties || bar.RenderTransform.HasAnimatedProperties).Any())
            throw new Exception($"Unexpected signal or animation with reduced motion: {expected}");
        if (indicator.ToolTip is not string { Length: > 0 } hint || AutomationProperties.GetName(value) != hint)
            throw new Exception($"Missing latency description: {expected}");
    }
}
