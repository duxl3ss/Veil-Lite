using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed class GeneralSettings
{
    public ClientTheme Theme { get; set; } = ClientTheme.Dark;
    public string Language { get; set; } = "system";
    public bool Advanced { get; set; }
    public bool AutoTags { get; set; }
    public bool ShowCountries { get; set; }
    public bool ShowSources { get; set; }
    public bool ShowTray { get; set; } = true;
    public bool HideTaskbar { get; set; }
    public bool LaunchAtLogin { get; set; }
    public bool CheckForReleases { get; set; } = true;
    public bool Notify { get; set; }
}

internal sealed partial class SettingsWindow
{
    static readonly string[] Languages = ["system", "en", "ru", "zh", "es", "hi", "ar", "fr", "pt", "de", "ja", "id", "tr"];
    internal static readonly string AppVersion = typeof(SettingsWindow).Assembly.GetName().Version!.ToString(3);

    void GeneralPage()
    {
        var g = draft.General;
        var appearance = Section("Оформление");
        Themes(appearance);
        Pick(appearance, "Язык", null, [L("Системный"), "English", "Русский", "中文", "Español", "हिन्दी", "العربية", "Français", "Português", "Deutsch", "日本語", "Bahasa Indonesia", "Türkçe"],
            Array.IndexOf(Languages, g.Language), i =>
            {
                g.Language = Languages[i];
                PreviewAppearance();
                FindFocus(Form, L("Язык"))?.Focus();
            }, localizeItems: false);
        Toggle(appearance, "Уменьшить анимацию", null, draft.ReduceMotion, reduced =>
        {
            draft.ReduceMotion = reduced;
            SyncAnimation();
        });

        var list = Section("Список серверов");
        Pick(list, "Интерфейс", null, ["Простой", "Расширенный"], g.Advanced ? 1 : 0, index =>
        {
            g.Advanced = g.AutoTags = g.ShowCountries = g.ShowSources = index == 1;
            Redraw();
        });
        Toggle(list, "Автоматические метки", "По названию сервера, транспорту и REALITY", g.AutoTags, on => g.AutoTags = on);
        Toggle(list, "Фильтры по странам", null, g.ShowCountries, on => g.ShowCountries = on);
        Toggle(list, "Вкладка «Источники»", null, g.ShowSources, on => g.ShowSources = on);
        var ping = Section("Пинг");
        string[] hints = ["Для TCP измеряется время соединения, для UDP — пинг узла по ICMP", "Задержка до сервера по ICMP"];
        Pick(ping, "Метод проверки", hints[(int)draft.PingMode], ["TCP", "ICMP"],
            (int)draft.PingMode, index => { draft.PingMode = (PingMode)index; Redraw(); });

        var window = Section("Окно и запуск");
        var tray = Toggle(window, "При закрытии сворачивать в трей", null, draft.Tray, on => draft.Tray = on);
        tray.IsEnabled = !g.HideTaskbar && g.ShowTray;
        var icon = Toggle(window, "Значок в области уведомлений", null, g.ShowTray, on =>
        {
            g.ShowTray = on;
            if (!on) draft.Tray = g.HideTaskbar = false;
            Redraw();
        });
        icon.IsEnabled = !g.HideTaskbar;
        Toggle(window, "Скрыть значок на панели задач", "Открывать Veil Lite через трей", g.HideTaskbar, on =>
        {
            g.HideTaskbar = on;
            if (on) draft.Tray = g.ShowTray = true;
            Redraw();
        }).IsEnabled = g.ShowTray;
        Toggle(window, "Запускать при входе в Windows", null, g.LaunchAtLogin, on => g.LaunchAtLogin = on);
        Toggle(window, "Подключаться при запуске Veil Lite", null, draft.ConnectOnStart, on => draft.ConnectOnStart = on);
        Toggle(window, "Уведомлять о подключении и отключении", g.ShowTray ? null : "Включите значок в области уведомлений",
            g.Notify && g.ShowTray, on => g.Notify = on).IsEnabled = g.ShowTray;

        Toggle(Section("Veil Lite"), "Проверять обновления на GitHub",
            "Раз в сутки. Скачивание только вручную", g.CheckForReleases, on => g.CheckForReleases = on);
    }

    void PreviewAppearance()
    {
        Appearance.Apply(draft.General);
        host.RefreshChrome();
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiCulture.IetfLanguageTag);
        FlowDirection = Appearance.Direction;
        BuildNav();
        Heading.Text = L(Titles[CurrentPage]);
        Hint(Heading, Heading.Text);
        RestoreNotice();
        Redraw();
        if (Motion.GetEnabled(this)) DialogMotion.FadeIn(Form);
    }

    void Themes(StackPanel section)
    {
        var grid = section.Put(new UniformGrid { Columns = 4, Rows = 1 }.Space(-4, 12, -4, 12));
        grid.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            grid.Columns = e.NewSize.Width < 360 ? 2 : 4;
            grid.Rows = 4 / grid.Columns;
        };
        string[] names = ["Системная", "Светлая", "Тёмная", "AMOLED"];
        foreach (var theme in Enum.GetValues<ClientTheme>())
        {
            string label = L(names[(int)theme]);
            var content = new StackPanel();
            var scene = content.Put(new Grid { Height = 68, ClipToBounds = true });
            var frame = scene.Put(new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                BorderBrush = theme == draft.General.Theme ? Ice : (Brush)FindResource("Edge")
            });
            var inner = new Grid { Margin = new Thickness(8) };
            frame.Child = inner;
            var surface = theme switch
            {
                ClientTheme.Light => "#F2F4F6",
                ClientTheme.Amoled => "#000000",
                _ => "#25272D"
            };
            frame.Background = Paint(surface);
            if (theme == ClientTheme.System)
                frame.Background = new LinearGradientBrush(new GradientStopCollection {
                    new(Colors.White,0), new(Colors.White,.4999), new(Color.FromRgb(37,39,45),.50),
                    new(Color.FromRgb(37,39,45),1)}, 0);
            bool light = theme is ClientTheme.Light or ClientTheme.System;
            var rails = inner.Put(new Grid { Width = 22, HorizontalAlignment = HorizontalAlignment.Left, Background = Paint(light ? "#DAE0E7" : "#20FFFFFF") });
            for (int j = 0; j < 3; j++)
                rails.Put(new Border { Width = 12, Height = 2, VerticalAlignment = VerticalAlignment.Top, Background = Paint(light ? "#808DA0" : "#A7AFBA") }.Space(0, 8 + j * 8));
            var area = inner.Put(new StackPanel().Space(30, 4, 0, 0));
            area.Put(new Border { Height = 4, Width = 24, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2), Background = Paint(theme == ClientTheme.Light ? "#242A35" : "#A9BDCF") });
            area.Put(new Border { Height = 12, CornerRadius = new CornerRadius(3), Background = Paint(light ? "#9ABEDA" : "#38556A") }.Space(0, 8));
            area.Put(new Border { Height = 8, CornerRadius = new CornerRadius(2), Background = Paint(light ? "#C6CFDA" : "#37383B") }.Space(0, 5));
            if (draft.General.Theme == theme)
            {
                var check = scene.Put(new Border
                {
                    Background = Ice,
                    CornerRadius = new CornerRadius(10),
                    Width = 20,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Child = Symbol("check", 14, (Brush)FindResource("Paper"))
                }.Space(0, 0, 6, 6));
                if (IsLoaded && Motion.GetEnabled(this)) Motion.Grow(check, .72);
            }
            var name = content.Put(Label(label, 13, theme == draft.General.Theme ? Ice : Quiet).Space(0, 6));
            name.TextAlignment = TextAlignment.Center;
            var button = ActionButton(label, content, () =>
            {
                if (theme == draft.General.Theme) return;
                draft.General.Theme = theme;
                Changed(WaveAction.Mode);
                PreviewAppearance();
            });
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(4);
            button.ToolTip = label;
            AutomationProperties.SetItemStatus(button, theme == draft.General.Theme ? L("Выбрано") : "");
            grid.Put(button);
        }
    }
}
