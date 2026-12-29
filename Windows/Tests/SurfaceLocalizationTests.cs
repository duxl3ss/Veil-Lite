using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Veil.Windows.Tests;

internal static class SurfaceLocalizationTests
{
    internal static void Run()
    {
        string previous = Strings.Current;
        var profiles = Library.Preview();
        profiles.ReduceMotion = true;
        var servers = profiles.Sources[0].Servers;
        servers[0] = servers[0] with { Alias = "Подключить" };
        var window = new MainWindow(profiles, preview: true)
        {
            ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Top = -20000, Left = -20000
        };
        try
        {
            window.Show();
            window.Connect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            foreach (var language in Strings.Languages)
            {
                Strings.Set(language);
                window.RefreshChrome();
                window.UpdateLayout();
                var direction = language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                Check(window.FlowDirection == direction && window.Brand.FlowDirection == FlowDirection.LeftToRight, "window direction");
                Check(window.Target.Text == "Подключить", "user-defined profile name was translated");
                Check(CountryFlag.Name("NL").Length > 0 && CountryFlag.Name("") == Strings.L("Без страны"), "country label");
                Check(window.Placeholder.Text == AutomationProperties.GetName(window.Query), "search accessibility label");
                Check(window.Message.Text.Contains("--preview"), "preview notice lost during language change");
                var ping = LatencyIndicator.Create(true, 180, false, false, false, false);
                Check(ping.ToolTip is string hint && hint.Contains("180"), "latency value missing");
                string progress = Strings.F("{0} из {1}", 2, 7);
                Check(progress.Contains('2') && progress.Contains('7'), "progress");
                Check(Strings.F("Удалить сервер «{0}»?", "{0} %@").Contains("{0} %@"), "profile name parsed as format");
                if (language != "ru")
                {
                    foreach (string text in new[]
                    {
                        window.Status.Text, window.Message.Text, window.Placeholder.Text, window.Counter.Text,
                        AutomationProperties.GetName(window.Add), AutomationProperties.GetName(window.Test),
                        AutomationProperties.GetName(window.Route), AutomationProperties.GetName(window.ClearQuery),
                        AutomationProperties.GetName(window.RemoveMarked), AutomationProperties.GetName(ping),
                        Strings.L("Сканирование QR-кода"), Strings.L("Не удалось прочитать буфер обмена")
                    })
                        Check(text.Length > 0 && !text.Any(c => c is >= '\u0400' and <= '\u04ff'), $"untranslated label {text}");
                }
            }

            Strings.Set("en");
            window.Query.Text = "Tokyo";
            window.RefreshChrome();
            Check(window.Rows.Items.Count == 2, "search by localized preview name");

            Strings.Set("ar");
            var import = new ImportWindow("https://example.invalid/");
            try
            {
                Check(import.FlowDirection == FlowDirection.RightToLeft, "Arabic import direction");
                var input = FindInput(import.Content as DependencyObject);
                Check(input is { FlowDirection: FlowDirection.LeftToRight }, "URL direction");
            }
            finally { import.Close(); }
        }
        finally
        {
            window.Close();
            Strings.Set(previous);
        }
    }

    static TextBox? FindInput(DependencyObject? node)
    {
        if (node is TextBox { AcceptsReturn: true } field) return field;
        if (node == null) return null;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            if (FindInput(child) is { } input) return input;
        return null;
    }

    static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Surface localization ({Strings.Current}): {scenario}");
    }
}
