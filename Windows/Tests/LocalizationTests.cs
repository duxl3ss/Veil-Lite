using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Veil.Windows.Tests;

internal static class LocalizationTests
{
    internal static void Run()
    {
        string previous = Strings.Current;
        var current = CultureInfo.CurrentUICulture;
        var inherited = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            var assembly = typeof(Strings).Assembly;
            var resources = assembly.GetManifestResourceNames().Where(n => n.StartsWith("Veil.Windows.Locale.", StringComparison.Ordinal));
            var labels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var resource in resources)
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
                Check(reader.ReadLine() == string.Join('\t', Strings.Languages), resource);
                while (reader.ReadLine() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    string key = line.Split('\t')[0].Replace("\\n", "\n");
                    Check(labels.Add(key), $"duplicate key {key}");
                }
            }
            Check(labels.Contains("Уменьшить анимацию") && labels.Contains("Служба Veil Lite") &&
                !labels.Contains("Обновления Veil") && labels.Contains("Сканирование QR-кода"), "missing desktop resources");
            string[] headings = ["Настройки", "Settings", "设置", "Ajustes", "सेटिंग्स", "الإعدادات",
                "Réglages", "Configurações", "Einstellungen", "設定", "Pengaturan", "Ayarlar"];
            Check(Strings.Languages.Length == headings.Length, "language count");
            string system = Strings.Set("system");
            foreach (var (index, code) in Strings.Languages.Index())
            {
                Check(Strings.Set(code) == code && Strings.UiCulture.TwoLetterISOLanguageName == code, code);
                Check(Strings.L("Настройки") == headings[index], "shared macOS translation");
                Check(Appearance.Direction == (code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight), "direction");
                foreach (string key in labels)
                {
                    string value = Strings.L(key);
                    Check(!string.IsNullOrWhiteSpace(value), key);
                    if (code != "ru") Check(!value.Any(c => c is >= '\u0400' and <= '\u04ff'), key);
                    if (!key.Contains("{0}")) continue;
                    string formatted = Strings.F(key, "alpha%@{9}", "beta");
                    Check(formatted.Contains("alpha%@{9}") && key.Contains("{1}") == formatted.Contains("beta"), key);
                }
                Check(Strings.F("{0:N1}", 1.5) == 1.5.ToString("N1", Strings.UiCulture), "number formatting");
                Check(Strings.L("Custom 123") == "Custom 123", "unrecognized text");
            }
            Check(Strings.Set("invalid") == "en" && Strings.Set("system") == system, "system language fallback");
            Check(Strings.F("%2$@, %1$ld %%", 12, "server") == "server, 12 %", "macOS format");
        }
        finally
        {
            Strings.Set(previous);
            CultureInfo.DefaultThreadCurrentUICulture = inherited;
            CultureInfo.CurrentUICulture = current;
        }
    }

    internal static void RunSettings()
    {
        string previous = Strings.Current;
        var profiles = Library.Preview();
        profiles.General.Language = "ru";
        profiles.ReduceMotion = true;
        var host = new MainWindow(profiles, preview: true)
        {
            ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -20000, Left = -20000
        };
        try
        {
            host.Show();
            host.OpenSettings(0);
            var dialog = host.PreferencesWindow!;
            SelectLanguage("العربية", "ar", 904);
            Check(dialog.FlowDirection == FlowDirection.RightToLeft && host.FlowDirection == FlowDirection.RightToLeft,
                "instant Arabic preview");
            Check(dialog.Wordmark.FlowDirection == FlowDirection.LeftToRight, "stable wordmark");
            Check(!Bounds(dialog.Wordmark).IntersectsWith(Bounds(dialog.Fold)), "wordmark overlaps navigation toggle");
            Rect Bounds(FrameworkElement element) =>
                element.TransformToAncestor(dialog.Root).TransformBounds(new Rect(element.RenderSize));
            dialog.ShowPage(1);
            Check(Children(dialog.Form).OfType<TextBox>().First().FlowDirection == FlowDirection.LeftToRight, "numeric input");
            CheckRusLabel();
            dialog.ShowPage(0);
            SelectLanguage("日本語", "ja", 904);
            Check(dialog.FlowDirection == FlowDirection.LeftToRight && profiles.General.Language == "ru", "uncommitted Japanese preview");
            dialog.Close();
            Check(Strings.Current == "ru" && host.Placeholder.Text == "Поиск серверов", "cancel restores main window");

            host.OpenSettings(0);
            dialog = host.PreferencesWindow!;
            SelectLanguage("Deutsch", "de", 548);
            dialog.ShowPage(1);
            CheckRusLabel();
            dialog.Commit();
            Check(host.PreferencesWindow == null && profiles.General.Language == "de", "saved language");
            host.OpenSettings(0);
            dialog = host.PreferencesWindow!;
            Check(LanguagePicker().SelectedItem as string == "Deutsch", "saved selection on reopen");
            LanguagePicker().SelectedIndex = 0;
            Check(dialog.Draft.General.Language == "system" && host.FlowDirection == Appearance.Direction, "system preview");
            dialog.Close();
            Check(Strings.Current == "de", "cancel restores saved language");

            ComboBox LanguagePicker() => Children(dialog.Form).OfType<ComboBox>()
                .Single(c => AutomationProperties.GetName(c) == Strings.L("Язык"));
            void CheckRusLabel()
            {
                dialog.UpdateLayout();
                var rus = Children(dialog.Form).OfType<CheckBox>().Single(box => AutomationProperties.GetName(box) == "RUS");
                var hint = AutomationProperties.GetHelpText(rus);
                Check(rus.IsVisible && hint.Contains(Strings.L("Экспериментально")) &&
                    hint.Contains(Strings.L(RusRouting.Hint)) && !hint.Contains("реальный IP"), "translated RUS controls");
                Capture("rus-" + Strings.Current, (int)host.ActualWidth);
            }
            void SelectLanguage(string native, string code, int width)
            {
                host.Width = width;
                LanguagePicker().SelectedItem = native;
                dialog.Scroll.ScrollToHome();
                dialog.UpdateLayout();
                dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                dialog.UpdateLayout();
                Check(Strings.Current == code && dialog.Draft.General.Language == code, "selection");
                WindowTests.CheckDesignCredit(dialog);
                Check(dialog.ApplyBtn.Content as string == Strings.L("Сохранить") && dialog.Heading.Text == Strings.L("Общие"),
                    "settings chrome");
                Check(LanguagePicker().Items.Count == Strings.Languages.Length + 1, "all choices including system");
                Capture(code, width);
            }
            void Capture(string code, int width)
            {
                var output = Environment.GetEnvironmentVariable("VEIL_LAYOUT_SHOTS");
                if (string.IsNullOrEmpty(output)) return;
                // Capture the root window's RTL transform as well as its content.
                var target = host;
                var bitmap = new RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(target);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(output, $"settings-{code}-{width}.png"));
                encoder.Save(file);
            }
        }
        finally
        {
            host.PreferencesWindow?.Close();
            host.Close();
            Strings.Set(previous);
        }
    }

    static IEnumerable<DependencyObject> Children(DependencyObject node)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }

    static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Locale {Strings.Current} · {scenario}");
    }
}
