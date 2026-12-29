using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public static class CountryFlag
{
    private const int TileWidth = 72, TileHeight = 48;
    private static readonly BitmapSource Atlas = LoadAtlas();
    private static readonly ImageBrush?[] Tiles = new ImageBrush[26 * 26];
    private static readonly Dictionary<(string Code, string Locale), string> Names = [];

    // RegionInfo.DisplayName can return the native country name regardless of the app language.
    // Windows ICU lets us request a display locale without changing the system locale.
    [DllImport("icu.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int uloc_getDisplayCountry(string locale, string language,
        [MarshalAs(UnmanagedType.LPWStr)] StringBuilder result, int capacity, ref int error);

    internal static string Name(string iso)
    {
        string code = iso.ToUpperInvariant();
        if (code == "UK") code = "GB";
        if (code is not [>= 'A' and <= 'Z', >= 'A' and <= 'Z']) return L("Без страны");
        var key = (code, Strings.Current);
        if (Names.TryGetValue(key, out string? name)) return name;
        try
        {
            int error = 0;
            var result = new StringBuilder(192);
            int length = uloc_getDisplayCountry("_" + code, Strings.Current, result, result.Capacity, ref error);
            if (error <= 0 && length > 0 && length < result.Capacity && result.ToString() != code)
                return Names[key] = result.ToString();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        try { return Names[key] = new RegionInfo(code).DisplayName; }
        catch (ArgumentException) { return L("Без страны"); }
    }

    public static FrameworkElement Create(string iso, double width = 24)
    {
        var code = iso?.Trim().ToUpperInvariant();
        if (code == "UK") code = "GB";
        var brush = Tile(code);
        FrameworkElement element = brush == null
            ? new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M2,8 A6,6 0 1 1 14,8 A6,6 0 1 1 2,8 M2,8 H14 M8,2 C4,4 4,12 8,14 C12,12 12,4 8,2"),
                Stroke = Brushes.Gray,
                StrokeThickness = 1.2,
                Stretch = Stretch.Uniform
            }
            : new Rectangle { Fill = brush, RadiusX = 2, RadiusY = 2 };
        element.FlowDirection = FlowDirection.LeftToRight;
        element.Width = width;
        element.Height = width * 2 / 3;
        element.VerticalAlignment = VerticalAlignment.Center;
        element.SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        AutomationProperties.SetName(element, brush == null ? L("Страна неизвестна") : Name(code!));
        return element;
    }

    private static BitmapSource LoadAtlas()
    {
        using var stream = typeof(CountryFlag).Assembly.GetManifestResourceStream("Veil.Windows.Flags.png")!;
        var png = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var atlas = new FormatConvertedBitmap(png, PixelFormats.Bgra32, null, 0);
        atlas.Freeze();
        return atlas;
    }

    private static ImageBrush? Tile(string? code)
    {
        if (code is not [>= 'A' and <= 'Z', >= 'A' and <= 'Z']) return null;
        int row = code[0] - 'A', column = code[1] - 'A', index = row * 26 + column;
        if (Tiles[index] is { } cached) return cached;

        var tile = new Int32Rect(column * TileWidth, row * TileHeight, TileWidth, TileHeight);
        // Empty two-letter combinations are transparent cells in the sheet.
        var sample = new byte[4];
        Atlas.CopyPixels(new Int32Rect(tile.X + 8, tile.Y + TileHeight / 2, 1, 1), sample, 4, 0);
        if (sample[3] == 0) return null;
        var brush = new ImageBrush(new CroppedBitmap(Atlas, tile));
        brush.Freeze();
        Tiles[index] = brush;
        return brush;
    }
}
