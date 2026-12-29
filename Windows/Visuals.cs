// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Veil.Windows;

internal static class Ui
{
    internal static Brush Paint(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }
    internal static Brush Ink = Paint("#F2F4F7"), Quiet = Paint("#A1A5AF"),
        Dim = Paint("#91959F"), Ice = Paint("#91D4FF"), Line = Paint("#2B2D32"),
        Red = Paint("#FFA2A6"), Green = Paint("#8EDAC3");
    internal static SolidColorBrush Mint = (SolidColorBrush)Paint("#71DFA9"),
        Amber = (SolidColorBrush)Paint("#F3C563"), Coral = (SolidColorBrush)Paint("#FF868C"),
        Lavender = (SolidColorBrush)Paint("#BAB9FF");
    internal static void SyncPalette()
    {
        var resources = Application.Current.Resources;
        Ink = (Brush)resources["Text"]; Quiet = (Brush)resources["Muted"]; Dim = (Brush)resources["Dim"];
        Ice = (Brush)resources["Ice"]; Line = (Brush)resources["Line"];
        bool light = Appearance.Light;
        Green = Mint = (SolidColorBrush)Paint(light ? "#08724C" : "#71DFA9");
        Red = Coral = (SolidColorBrush)Paint(light ? "#B42A38" : "#FF868C");
        Amber = (SolidColorBrush)Paint(light ? "#955B00" : "#F3C563");
        Lavender = (SolidColorBrush)Paint(light ? "#4C41AA" : "#BAB9FF");
    }
    internal static TextBlock Label(string text, double size = 14, Brush? brush = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? Ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    internal static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in items) row.Children.Add(item);
        return row;
    }
    internal static T Space<T>(this T element, double left = 0, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement
    {
        element.Margin = new Thickness(left, top, right, bottom);
        return element;
    }
    internal static T Put<T>(this Panel panel, T child, int column = 0, int row = 0) where T : UIElement
    {
        Grid.SetColumn(child, column); Grid.SetRow(child, row);
        panel.Children.Add(child);
        return child;
    }
    internal static Grid Columns(params double[] sizes)
    {
        var grid = new Grid();
        foreach (var width in sizes) grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = width switch
            { 0 => GridLength.Auto, < 0 => new GridLength(-width, GridUnitType.Star), _ => new GridLength(width) }
        });
        return grid;
    }
    internal static void Hint(FrameworkElement element, string text)
    {
        element.ToolTip = text;
        AutomationProperties.SetName(element, text);
    }
    internal static Button ActionButton(string name, object content, Action click, string? style = null)
    {
        var b = new Button { Content = content };
        if (style != null) b.SetResourceReference(FrameworkElement.StyleProperty, style);
        AutomationProperties.SetName(b, name);
        b.Click += (_, _) => click();
        return b;
    }
    internal static object Caption(string icon, string title, Brush? brush = null, bool bold = false, double size = 14) =>
        Row(Symbol(icon, 18, brush), Label(title, size, brush, bold).Space(8));

    // Two folded ribbons form the Lite mark.
    internal static readonly Geometry Logo = Geometry.Parse("M3 3 H9 L14 16 L11 22 Z M15 3 H21 L16 14 L13 7 Z");
    static readonly Dictionary<string, string> Paths = new()
    {
        ["panel"] = "M5 4H19Q21 4 21 6V18Q21 20 19 20H5Q3 20 3 18V6Q3 4 5 4Z M9 4V20",
        ["shield"] = "M12 2L21 6V11Q21 18 12 22Q3 18 3 11V6Z M12 2V22",
        ["download"] = "M12 3V15M7 10L12 15L17 10 M3 15V18Q3 21 6 21H18Q21 21 21 18V15",
        ["rules"] = "M5 19V9Q5 6 8 6H21M17 2L21 6L17 10 M5 13Q5 10 10 15L14 18H21 M17 14L21 18L17 22",
        ["groups"] = "M12 2L22 7L12 12L2 7Z M2 12L12 17L22 12 M2 17L12 22L22 17",
        ["globe"] = "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12 M2 12H22 M12 2C6 7 6 17 12 22 C18 17 18 7 12 2Z",
        ["power"] = "M12 2V11 M6.2 5.3 A9 9 0 1 0 17.8 5.3",
        ["search"] = "M18 10.6 A7.4 7.4 0 1 1 3.2 10.6 A7.4 7.4 0 0 1 18 10.6 M16.1 16.1L21 21",
        ["close"] = "M5 5L19 19 M19 5L5 19",
        ["min"] = "M4 12H20",
        ["max"] = "M4 4H20V20H4Z",
        ["restore"] = "M8 7V4H20V16H17 M4 8H16V20H4Z",
        ["link"] = "M10 14L14 10 M8 10L6 10 3.8 12.2 A5.6 5.6 0 0 0 11.8 20.2L14 18 14 16 M10 8V6L12.2 3.8A5.6 5.6 0 0 1 20.2 11.8L18 14H16",
        ["filter"] = "M3 6H6M10 6H21M3 12H14M18 12H21M3 18H8M12 18H21 M10 6A2 2 0 1 0 6 6A2 2 0 0 0 10 6 M18 12A2 2 0 1 0 14 12A2 2 0 1 0 18 12 M12 18A2 2 0 1 0 8 18A2 2 0 1 0 12 18",
        ["plus"] = "M12 4V20 M4 12H20",
        ["down"] = "M5 9L12 16L19 9",
        ["right"] = "M9 5L16 12L9 19",
        ["check"] = "M4 12L9 17L20 6",
        ["refresh"] = "M21 5V10H16 M3 19V14H8 M20.7 9.5A9 9 0 0 0 4 8 M3.3 14.5A9 9 0 0 0 20 16",
        ["ping"] = "M3 18A10 10 0 1 1 21 18L3 18Z M11 15L17 9 M13 15A1.5 1.5 0 1 0 10 15A1.5 1.5 0 1 0 13 15",
        ["logs"] = "M4 6H20 M4 12H16 M4 18H12",
        ["settings"] = "M10 2H14L14.7 4.7L17 5.7L19.6 4.7L22 8.6L19.9 10.7V13.3L22 15.4L19.6 19.3L17 18.3L14.7 19.3L14 22H10L9.3 19.3L7 18.3L4.4 19.3L2 15.4L4.1 13.3V10.7L2 8.6L4.4 4.7L7 5.7L9.3 4.7Z M15.5 12 A3.5 3.5 0 1 0 8.5 12A3.5 3.5 0 0 0 15.5 12",
        ["server"] = "M4 4H20Q21 4 21 5V9Q21 10 20 10H4Q3 10 3 9V5Q3 4 4 4 M4 14H20Q21 14 21 15V19Q21 20 20 20H4Q3 20 3 19V15Q3 14 4 14 M7 7H7.2 M7 17H7.2",
        ["more"] = "M4 12h.2M12 12h.2M20 12h.2",
        ["star"] = "M12 2L15.1 8.5L22 9.4L17 14.4L18.2 21.3L12 18L5.8 21.3L7 14.4L2 9.4L8.9 8.5Z",
        ["qr"] = "M3 3H9V9H3ZM15 3H21V9H15ZM3 15H9V21H3ZM15 15H17V17H15ZM21 15V18M21 21H18M14 21V20",
        ["activity"] = "M2 12H6L10 3L14 21L18 12H22",
        ["warning"] = "M12 3L22 20H2Z M12 9V13 M12 16V16.2",
        ["info"] = "M22 12A10 10 0 1 1 2 12A10 10 0 1 1 22 12 M12 11V16 M12 7V7.2",
        ["lock"] = "M6 10V8A6 6 0 0 1 18 8V10 M5 10H19Q21 10 21 12V19Q21 21 19 21H5Q3 21 3 19V12Q3 10 5 10Z M12 14V17",
        ["stop"] = "M6 5H18Q19 5 19 6V18Q19 19 18 19H6Q5 19 5 18V6Q5 5 6 5Z",
    };

    internal static Viewbox Symbol(string key, double size = 18, Brush? color = null)
    {
        var path = new Path
        {
            Data = Geometry.Parse(Paths[key]),
            Stroke = color ?? Ink,
            StrokeThickness = key == "more" ? 3.2 : 1.75,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        var c = new Canvas { Width = 24, Height = 24 };
        // Navigation follows reading direction. A check mark, refresh arrow or QR glyph keeps its shape.
        if (key is not ("panel" or "rules" or "right" or "logs")) c.FlowDirection = FlowDirection.LeftToRight;
        c.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = c, VerticalAlignment = VerticalAlignment.Center };
    }
    internal static Button IconButton(string icon, string title, Action handler, double width = 36)
    {
        var b = ActionButton(title, Symbol(icon, 18, Quiet), handler);
        b.Width = width; b.Height = 32; b.Padding = new Thickness(0); Hint(b, title); return b;
    }
}
