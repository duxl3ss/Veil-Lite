// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Globalization;
using System.Windows.Data;

namespace Veil.Windows;

// WPF sizes and drags the thumb using the Track's viewport, ignoring Thumb.MinHeight.
// Enlarge only that viewport. The ScrollViewer keeps its actual page size and range.
public sealed class ScrollThumbViewport : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is not [double page, double max, double min, double height]) return 0d;
        if (height <= 0 || max <= min || !double.IsFinite(page)) return page;
        double grip = Math.Min(48, height / 2);
        return Math.Max(page, (max - min) * grip / (height - grip));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
