using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    static readonly string[] TargetTitles = ["Через прокси", "Напрямую", "Блокировать"];
    string? editingRule, editingGroup;
    RouteResolver? editingResolver;
    bool focusRoute;

    string? ValidateRouting()
    {
        if (RoutingConfig.Validate(draft) is { } problem) return problem;
        if (!host.IsPreview && draft.Routing.UsesGeo && !RoutingAssets.GeoReady)
            return RoutingAssets.GeoHint;
        return null;
    }

    static string[] Values(string value) =>
        value.Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    void RouteFocus(TextBox name)
    {
        if (!focusRoute) return;
        focusRoute = false;
        name.Loaded += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (!name.IsVisible) return;
            name.BringIntoView();
            name.Focus();
            name.SelectAll();
            if (Motion.GetEnabled(name)) Motion.Reveal(name, 3, .65);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    // One line of actions keeps the standard hit targets even in the collapsed sidebar layout.
    Button RouteRow(StackPanel owner, string title, string detail, bool open, Action edit, Action? remove,
        Action? up = null, Action? down = null, bool sortable = false)
    {
        var row = owner.Put(Columns(-1, 0).Space(0, 4, 0, 4));
        var main = Columns(24, -1);
        main.Put(Symbol(open ? "down" : "right", 16, open ? Ice : Quiet));
        var labels = main.Put(new StackPanel(), 1);
        labels.Put(Label(title, 14, open ? Ice : Ink, open));
        labels.Put(Label(detail, 12, Quiet).Space(0, 2));
        var editButton = row.Put(ActionButton(title, main, edit));
        editButton.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        editButton.ToolTip = $"{title}\n{detail}";
        editButton.Padding = new Thickness(0, 4, 4, 4);
        var actions = row.Put(Row(), 1);
        if (sortable)
        {
            var before = actions.Put(IconButton("down", L("Выше") + " · " + title, () => up?.Invoke(), 32));
            ((FrameworkElement)before.Content).RenderTransformOrigin = new Point(.5, .5);
            ((FrameworkElement)before.Content).RenderTransform = new RotateTransform(180);
            before.IsEnabled = up != null;
            actions.Put(IconButton("down", L("Ниже") + " · " + title, () => down?.Invoke(), 32)).IsEnabled = down != null;
        }
        if (remove != null) actions.Put(IconButton("close", L("Удалить") + " · " + title, remove, 32));
        return editButton;
    }

    void RulesPage()
    {
        var s = draft.Routing;
        var mode = Section("Маршрут по умолчанию");
        Pick(mode, "Режим", "Исключения отправляют трафик напрямую",
            ["Весь трафик", "Кроме локальной сети", "Кроме Китая и LAN", "Кроме России и LAN", "Свои правила"],
            Math.Max(0, Array.IndexOf(RoutingConfig.Presets, s.Preset)), index =>
            {
                s.Preset = RoutingConfig.Presets[index];
                Redraw();
            });
        Toggle(mode, "Блокировать рекламу", "По категории рекламы в базе GeoSite", s.BlockAds,
            value => { s.BlockAds = value; Redraw(); });
        if (s.UsesGeo && !RoutingAssets.GeoReady)
            Note(mode, RoutingAssets.GeoHint, Amber);
        var list = Section("Свои правила", "Сначала проверяются указанные адреса, затем системные исключения и приложения. В каждой группе действует первое совпадение");
        var templates = RouteTemplates();
        int template = 0;
        Pick(list, "Шаблон", null, templates.Select(t => t.Title).ToArray(), 0, i => template = i);
        Command(list, "Новое правило", null, "Добавить", () => AddRule(templates[template].Create()));

        void AddRule(RouteRule rule)
        {
            rule.Name = L(rule.Name);
            s.Rules.Add(rule);
            editingRule = rule.Id;
            focusRoute = true;
            Redraw();
        }

        var choice = s.Rules.Count > 0 ? RoutingTargets() : [];
        for (int i = 0; i < s.Rules.Count; i++)
        {
            int index = i;
            var rule = s.Rules[i];
            bool open = editingRule == rule.Id;
            string name = string.IsNullOrWhiteSpace(rule.Name) ? L("Новое правило") : rule.DisplayName;
            string target = choice.FirstOrDefault(x => x.Id == rule.Target).Name ?? L("Нет маршрута");
            void Move(int to)
            {
                s.Rules.RemoveAt(index);
                s.Rules.Insert(to, rule);
                Redraw();
            }
            var button = RouteRow(list, name, rule.Enabled ? target : L("Выключено"), open,
                () => { editingRule = open ? null : rule.Id; Redraw(); },
                () => { s.Rules.Remove(rule); Redraw(); },
                i > 0 ? () => Move(index - 1) : null, i < s.Rules.Count - 1 ? () => Move(index + 1) : null, true);
            button.AllowDrop = true;
            Point? origin = null;
            button.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(button);
            button.MouseMove += (_, e) =>
            {
                if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || origin is not Point start
                    || (e.GetPosition(button) - start).Length < 8) return;
                origin = null;
                DragDrop.DoDragDrop(button, new DataObject("Veil.RouteRule", rule.Id), DragDropEffects.Move);
            };
            button.Drop += (_, e) =>
            {
                if (e.Data.GetData("Veil.RouteRule") is not string id) return;
                var from = s.Rules.FindIndex(r => r.Id == id);
                if (from < 0 || from == index) return;
                var item = s.Rules[from];
                s.Rules.RemoveAt(from);
                s.Rules.Insert(from < index ? index - 1 : index, item);
                Redraw();
            };
            if (open) EditRule(list, rule, [.. choice]);
        }
        var quick = Section("Быстрые правила", "Выберите сервис, чтобы добавить правило. Повторный выбор уберёт его");
        var presets = quick.Put(new WrapPanel().Space(0, 8));
        foreach (var preset in QuickRoutes())
        {
            var exists = s.FindQuickRule(preset);
            var title = preset.DisplayName;
            var button = presets.Put(ActionButton(title, exists != null ? Caption("check", title, Ice) : title,
                () =>
                {
                    if (exists == null) s.Rules.Add(preset);
                    else s.Rules.Remove(exists);
                    Redraw();
                }, "Soft").Space(0, 0, 8, 8));
            button.Height = 36;
            if (exists != null)
            {
                button.SetResourceReference(Control.BackgroundProperty, "Selection");
                button.BorderBrush = Appearance.Light ? Paint("#98BED6") : Paint("#35576C");
            }
        }
    }

    List<(string Id, string Name)> RoutingTargets()
    {
        var entries = RoutingConfig.Targets.Zip(TargetTitles, (id, name) => (Id: id, Name: L(name))).ToList();
        entries.AddRange(draft.Routing.Groups.Select(g => ("grp-" + g.Id, L("Группа") + " · " + g.Name)));
        entries.AddRange(draft.Sources.SelectMany(src => src.Servers.Select(server =>
            ("srv-" + server.Id, host.ServerTitle(server) + " · " + MainWindow.SourceTitle(src)))));
        return entries;
    }

    void EditRule(StackPanel owner, RouteRule r, List<(string Id, string Name)> targets)
    {
        var panel = owner.Put(new StackPanel().Space(0, 4, 0, 12));
        RouteFocus(Field(panel, "Название", null, r.DisplayName, r.Rename));
        Toggle(panel, "Правило включено", null, r.Enabled, value => r.Enabled = value);
        if (!targets.Any(t => t.Id == r.Target)) targets.Add((r.Target, L("Выберите маршрут")));
        Pick(panel, "Маршрут", null, targets.Select(t => t.Name).ToArray(),
            targets.FindIndex(t => t.Id == r.Target), i => r.Target = targets[i].Id, localizeItems: false);
        Field(panel, "Домены", "По одному в строке или через запятую. Поддерживаются domain, full, keyword, regexp и geosite",
            string.Join('\n', r.Domains), value => r.Domains = Values(value), true);
        Field(panel, "IP и подсети", "Поддерживаются CIDR и geoip", string.Join('\n', r.IPs),
            value => r.IPs = Values(value), true);
        var apps = Field(panel, "Приложения", "Имена файлов через запятую. Для сопоставления процессов нужен TUN",
            string.Join(", ", r.Processes), value => r.Processes = Values(value));
        Command(panel, "Файл приложения", null, "Выбрать", () =>
        {
            var pick = new OpenFileDialog { Filter = L("Приложения Windows") + "|*.exe", Multiselect = true };
            if (pick.ShowDialog(host) != true) return;
            apps.Text = string.Join(", ", r.Processes.Concat(pick.SafeFileNames).Distinct(StringComparer.OrdinalIgnoreCase));
        });
        Pick(panel, "Транспорт", null, ["Любой", "TCP", "UDP"], r.Network == "tcp" ? 1 : r.Network == "udp" ? 2 : 0,
            i => r.Network = i == 1 ? "tcp" : i == 2 ? "udp" : "");
        Field(panel, "Протоколы", "Например, http, tls, quic или bittorrent", string.Join(", ", r.Protocols),
            value => r.Protocols = Values(value.ToLowerInvariant()));
        Field(panel, "Порты", "Например, 80, 443, 8000–8080", r.Port, value => r.Port = value.Replace('–', '-')).Width = 196;
        Pick(panel, "Направление портов", null, ["Назначение", "Источник"], r.Source ? 1 : 0, i => r.Source = i == 1);
        Command(panel, "Редактор правила", "Изменения вступят в силу после сохранения настроек", "Свернуть раздел",
            () => { editingRule = null; Redraw(); });
    }

    static (string Title, Func<RouteRule> Create)[] RouteTemplates() =>
    [
        ("Пустое правило", () => new()),
        ("Приложение через сервер", () => new() { Name = "Приложение" }),
        ("Торренты напрямую", () => new() { Name = "Торренты", Target = "direct", Processes = ["transmission-qt.exe", "qbittorrent.exe", "deluge.exe"] }),
        ("Стриминг через прокси", () => new() { Name = "Стриминг", Domains = ["geosite:netflix", "geosite:youtube", "geosite:disney", "geosite:spotify"] }),
        ("Блокировать QUIC", () => new() { Name = "Блокировать QUIC", Target = "block", Port = "443", Network = "udp" }),
        ("Локальная сеть напрямую", () => new() { Name = "Локальная сеть", Target = "direct", IPs = RoutingConfig.Private })
    ];

    internal static RouteRule[] QuickRoutes() =>
    [
        new() { QuickRoute = "ai", Name = "OpenAI, Claude и Gemini", Domains = ["openai.com", "chatgpt.com", "oaistatic.com", "oaiusercontent.com", "anthropic.com", "claude.ai", "claudeusercontent.com", "gemini.google.com", "aistudio.google.com", "generativelanguage.googleapis.com"] },
        new() { QuickRoute = "youtube", Name = "YouTube", Domains = ["youtube.com", "youtu.be", "googlevideo.com", "ytimg.com", "ggpht.com"] },
        new() { QuickRoute = "discord", Name = "Discord", Domains = ["discord.com", "discord.gg", "discordapp.com", "discordapp.net", "discord.media"] },
        new() { QuickRoute = "instagram", Name = "Instagram", Domains = ["instagram.com", "cdninstagram.com"] },
        new() { QuickRoute = "twitch", Name = "Twitch", Domains = ["twitch.tv", "ttvnw.net", "jtvnw.net"] },
        new() { QuickRoute = "telegram", Name = "Telegram", Domains = ["telegram.org", "t.me", "tdesktop.com"], IPs = ["91.108.4.0/22", "91.108.8.0/22", "91.108.12.0/22", "91.108.16.0/22", "91.108.20.0/22", "91.108.56.0/22", "149.154.160.0/20"] },
        new() { QuickRoute = "twitter", Name = "X / Twitter", Domains = ["x.com", "twitter.com", "twimg.com", "t.co"] },
        new() { QuickRoute = "ru-sites", Name = "Российские сайты", Target = "direct", Domains = ["geosite:category-ru", "ru", "xn--p1ai"], IPs = ["geoip:ru"] },
        new() { QuickRoute = "torrents", Name = "Торренты напрямую", Target = "direct", Processes = ["transmission-qt.exe", "qbittorrent.exe", "deluge.exe"], Protocols = ["bittorrent"] }
    ];
}
