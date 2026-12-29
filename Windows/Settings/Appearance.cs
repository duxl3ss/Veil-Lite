// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../../LICENSE-DESIGN.md.
using Microsoft.Win32;
using System.Windows;
using System.Windows.Media;

namespace Veil.Windows;

internal enum ClientTheme { System, Light, Dark, Amoled }

internal static class Appearance
{
    internal static bool Light { get; private set; }
    internal static ClientTheme Active { get; private set; } = ClientTheme.Dark;
    internal static ClientTheme Resolve(ClientTheme theme)
    {
        if (theme != ClientTheme.System) return theme;
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0) is 1 ? ClientTheme.Light : ClientTheme.Dark;
        }
        catch { return ClientTheme.Dark; }
    }

    internal static void Apply(GeneralSettings general)
    {
        Strings.Set(general.Language);
        var theme = Resolve(general.Theme);
        if (Active == theme && Application.Current.Resources.Contains("Selection")) return;
        Active = theme;
        Light = theme == ClientTheme.Light;
        bool oled = theme == ClientTheme.Amoled;
        var app = Application.Current;
        void Set(string key, string dark, string light, string? black = null)
        {
            app.Resources[key] = Ui.Paint(Light ? light : oled && black != null ? black : dark);
        }
        Set("Paper", "#101113", "#F6F7F9", "#000000");
        Set("Sidebar", "#0C0D0F", "#EDF0F4", "#000000");
        Set("Panel", "#191A1E", "#FFFFFF", "#0B0B0C");
        Set("Control", "#222429", "#F3F5F8", "#151517");
        Set("Field", "#141518", "#FFFFFF", "#050505");
        Set("Edge", "#35383E", "#CFD4DB", "#2D2D30");
        Set("Text", "#F3F4F7", "#171A20");
        Set("Muted", "#A2A6AF", "#525C69");
        Set("Dim", "#90949E", "#5B6473");
        Set("Line", "#2B2D32", "#DBDFE5", "#212124");
        Set("Ice", "#91D4FF", "#006899");
        Set("Hover", "#30353C", "#E5EAF1");
        Set("Selection", "#192C3A", "#D9EBFA", "#0C2232");
        Set("Footer", "#121316", "#EEF1F5", "#000000");
        Set("Primary", "#F3F5F8", "#1B2028");
        Set("PrimaryInk", "#0A0B0D", "#FFFFFF");
        Set("HoverOverlay", "#16FFFFFF", "#10000000");
        Set("Hero", "#090A0C", "#E1E9F4", "#000000");
        Set("Modes", "#DD1B1D21", "#C8D1DF", "#19191A");
        Set("TrackOff", "#464A52", "#C8CDD6");
        Set("TrackThumb", "#F3F4F7", "#FFFFFF");
        // WPF's Colors.Transparent carries white RGB. Interpolate only alpha over the fabric.
        var top = ((SolidColorBrush)app.Resources["Hero"]).Color;
        var bottom = ((SolidColorBrush)app.Resources["Paper"]).Color;
        static Color Opacity(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
        app.Resources["VeilShade"] = new LinearGradientBrush(new GradientStopCollection {
            new(Opacity(top, 153), 0), new(Opacity(top, 0), .24),
            new(Opacity(bottom, 0), .78), new(bottom, 1) }, 90);
        Ui.SyncPalette();
    }

    internal static FlowDirection Direction => Strings.Current == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
}
