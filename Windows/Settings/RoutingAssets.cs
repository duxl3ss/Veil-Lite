using static Veil.Windows.Strings;

namespace Veil.Windows;

// Optional, user-supplied databases only. The tunnel service receives the same
// two files over the local pipe when a route actually references a Geo category.
internal static class RoutingAssets
{
    internal static readonly string DataDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeilLite");
    internal static readonly string GeoDirectory = Path.Combine(DataDirectory, "routing", "geo");
    internal static bool GeoReady => File.Exists(Path.Combine(GeoDirectory, "geoip.dat")) &&
        File.Exists(Path.Combine(GeoDirectory, "geosite.dat"));
    internal static string GeoHint => $"{L("Дополнительно")} → {L("Базы GeoIP и GeoSite")} · geoip.dat, geosite.dat";
}
