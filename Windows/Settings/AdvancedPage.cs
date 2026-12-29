using System.Diagnostics;

namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    void AdvancedPage()
    {
        var data = Section("Обслуживание");
        Command(data, "Папка данных", "Настройки и зашифрованные профили", "Открыть",
            () => OpenLocalFolder(RoutingAssets.DataDirectory)).IsEnabled = !host.IsPreview;
        Command(data, "Базы GeoIP и GeoSite", "geoip.dat · geosite.dat", "Открыть",
            () => OpenLocalFolder(RoutingAssets.GeoDirectory)).IsEnabled = !host.IsPreview;
        AddReset();
    }

    void OpenLocalFolder(string path)
    {
        if (host.IsPreview) return;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception) { Error("Не удалось открыть папку данных Veil Lite"); }
    }
}
