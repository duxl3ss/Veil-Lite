using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

// Auto-tags never overwrite user labels or store anything from a link. Cache
// only the approved transport words, keyed by immutable server instance.
internal static class ServerFacets
{
    static readonly HashSet<string> Vocabulary = new(StringComparer.OrdinalIgnoreCase)
    {
        "premium", "basic", "standard", "pro", "plus", "lite", "free", "trial", "test", "beta",
        "backup", "reserve", "direct", "relay", "bridge", "cdn", "game", "gaming", "stream", "streaming", "media",
        "ipv6", "ipv4", "nat", "dedicated", "shared", "fast", "slow", "home", "work", "office", "mobile", "unlim", "unlimited"
    };
    static readonly ConditionalWeakTable<Server, string[]> Derived = new();

    internal static string Country(Library lib, Server server) => server.DisplayCountry;

    internal static IEnumerable<string> Tags(Server server, bool automatic) =>
        automatic ? Derived.GetValue(server, Generate) : server.Tags;

    static string[] Generate(Server server)
    {
        var tags = new List<string>(server.Tags);
        string? network = null, security = null;
        var raw = server.Profile.Trim();
        if (raw.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
            raw = ProfileParser.Decode(raw[8..].Split('#')[0]) ?? "";
        if (raw.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var cfg = doc.RootElement;
                if (cfg.TryGetProperty("outbounds", out var outs) && outs.ValueKind == JsonValueKind.Array && outs.GetArrayLength() > 0) cfg = outs[0];
                if (cfg.TryGetProperty("streamSettings", out var stream)) cfg = stream;
                if (cfg.TryGetProperty("network", out var net) || cfg.TryGetProperty("net", out net)) network = net.ToString();
                if (cfg.TryGetProperty("security", out var secure)) security = secure.ToString();
                if (cfg.TryGetProperty("transport", out var tr) && tr.TryGetProperty("type", out var kind)) network = kind.ToString();
                if (cfg.TryGetProperty("tls", out var tls) && tls.ValueKind == JsonValueKind.Object &&
                    tls.TryGetProperty("reality", out var reality) && reality.TryGetProperty("enabled", out var on)
                    && on.ValueKind == JsonValueKind.True) security = "reality";
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { }
        }
        else if (raw.IndexOf('?') is int query && query >= 0)
        {
            foreach (var item in raw[(query + 1)..].Split('#', 2)[0].Split('&'))
            {
                var parts = item.Split('=', 2);
                if (parts.Length < 2) continue;
                if (parts[0] == "type") network = parts[1];
                else if (parts[0] == "security") security = parts[1];
            }
        }
        if (network?.ToLowerInvariant() is "ws" or "grpc" or "http" or "h2" or "quic" or "kcp" or "xhttp" or "httpupgrade" or "splithttp")
            tags.Add(network.ToLowerInvariant());
        if (security?.Equals("reality", StringComparison.OrdinalIgnoreCase) == true) tags.Add("reality");
        foreach (var token in Regex.Split(server.Title, @"[^\p{L}\p{N}]+"))
            if (Vocabulary.Contains(token)) tags.Add(token.ToLowerInvariant());
        return tags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

public partial class MainWindow
{
    bool viewingSources;
    string? sourceTab;

    string EffectiveCountry(Server s) => ServerFacets.Country(lib, s);
    IEnumerable<string> EffectiveTags(Server s) => ServerFacets.Tags(s, lib.General.AutoTags);

    Source? CurrentSource()
    {
        if (!lib.General.ShowSources || lib.Sources.Count == 0) viewingSources = false;
        if (!viewingSources) return null;
        var current = lib.Sources.FirstOrDefault(source => source.Id == sourceTab)
            ?? lib.Sources.OrderByDescending(source => source.Pinned).First();
        sourceTab = current.Id;
        return current;
    }

    void UpdateFilterBar()
    {
        var source = CurrentSource();
        var focused = Keyboard.FocusedElement is Button prior && FilterBar.IsKeyboardFocusWithin
            ? AutomationProperties.GetName(prior) : null;
        double previousScroll = FilterBar.Children.OfType<Grid>().FirstOrDefault()?.Children
            .OfType<ScrollViewer>().FirstOrDefault()?.HorizontalOffset ?? 0;
        FilterBar.Children.Clear();
        bool tabs = lib.General.ShowSources && lib.Sources.Count > 0;
        var countries = lib.General.ShowCountries && !viewingSources
            ? lib.All.Where(s => !s.Hidden || includeHidden).Select(EffectiveCountry)
                .Where(code => code.Length > 0).Distinct().OrderBy(CountryName).ToArray() : [];
        if (!tabs && countries.Length == 0) { FilterBar.Visibility = Visibility.Collapsed; return; }
        FilterBar.Visibility = Visibility.Visible;
        var line = FilterBar.Put(Columns(0, -1).Space(small ? 14 : 24, 0, small ? 14 : 24, 12));
        var mode = line.Put(Row());
        var chips = Row();
        var scroll = line.Put(new ScrollViewer
        {
            Content = chips,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            Focusable = false
        }, 1);
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (scroll.ScrollableWidth <= 0) return;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - Math.Sign(e.Delta) * 112);
            e.Handled = true;
        };
        scroll.ScrollToHorizontalOffset(previousScroll);
        Button? restore = null;
        void Tab(StackPanel parent, string name, UIElement content, bool selected, Action change)
        {
            var button = parent.Put(ActionButton(name, content, () =>
            {
                change();
                Fabric.React(WaveAction.Filter);
                Rebuild();
                if (Motion.GetEnabled(this)) Motion.Reveal(Rows, 4, .58);
            }).Space(0, 0, 4));
            if (name == focused) restore = button;
            button.ToolTip = name;
            button.Height = 32;
            button.Padding = new Thickness(10, 4, 10, 4);
            if (selected)
            {
                button.SetResourceReference(Control.BackgroundProperty, "Selection");
                button.BorderBrush = Appearance.Light ? Paint("#98BED6") : Paint("#385D76");
                button.BorderThickness = new Thickness(1);
            }
        }
        if (tabs)
        {
            Tab(mode, L("Серверы"), Label(L("Серверы"), 13, !viewingSources ? Ice : Quiet), !viewingSources, () => viewingSources = false);
            Tab(mode, L("Источники"), Label(L("Источники"), 13, viewingSources ? Ice : Quiet), viewingSources, () => viewingSources = true);
        }
        if (source != null)
        {
            foreach (var item in lib.Sources.OrderByDescending(s => s.Pinned))
            {
                var title = Label(SourceTitle(item), 13, item == source ? Ice : Quiet);
                title.MaxWidth = small ? 108 : 184;
                var tab = Row();
                if (item.Pinned) tab.Put(Symbol("star", 14, Amber).Space(0, 0, 6));
                if (IsSubscriptionHeader(item)) tab.Put(SubscriptionMonogram.Create(item.Name, 16).Space(0, 0, 6));
                tab.Put(title);
                Tab(chips, SourceTitle(item), tab,
                    item == source, () => sourceTab = item.Id);
            }
        }
        else if (countries.Length > 0)
        {
            Tab(chips, L("Все страны"), Label(L("Все"), 13, country == null ? Ice : Quiet), country == null, () => country = null);
            foreach (var code in countries)
                Tab(chips, CountryName(code), Row(CountryFlag.Create(code, 18),
                    Label(code, 12, code == country ? Ice : Quiet).Space(6)), code == country,
                    () => country = country == code ? null : code);
        }
        restore?.Focus();
    }

    Grid SourceSummary(Source source, int shown)
    {
        var card = Columns(-1, 0, 0, 0).Space(small ? 14 : 24, 4, small ? 14 : 24, 12);
        var text = card.Put(new StackPanel { VerticalAlignment = VerticalAlignment.Center });
        var heading = text.Put(Columns(0, -1));
        if (IsSubscriptionHeader(source)) heading.Put(SubscriptionMonogram.Create(source.Name, 20).Space(0, 0, 8));
        heading.Put(Label(SourceTitle(source), 16, Ink, true), 1).ToolTip = SourceTitle(source);
        string kind = L(source.Url == null ? "Вручную" : "Подписка");
        text.Put(Label($"{kind}  ·  {shown} / {source.Servers.Count}", 13, Quiet).Space(0, 4));
        if (small && source.Expiry != null) text.Put(SubscriptionExpiry(source));
        else if (source.Expiry != null)
            card.Put(SubscriptionExpiry(source).Space(8, 0, 8), 1);
        var pin = card.Put(IconButton("star", L(source.Pinned ? "Открепить источник" : "Закрепить источник"), () =>
        {
            int index = lib.Sources.FindIndex(s => s.Id == source.Id);
            if (index < 0) return;
            lib.Sources[index] = lib.Sources[index] with { Pinned = !source.Pinned };
            Render(true);
            Fabric.React(WaveAction.Save);
        }), 2);
        if (source.Pinned) pin.Content = Symbol("star", 18, Amber);
        card.Put(SourceActions(source, source.Servers), 3);
        card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var controls = card.Put(new WrapPanel().Space(0, 8), 0, 1);
        Grid.SetColumnSpan(controls, 4);
        void ActionLink(string label, Action click)
        {
            var button = controls.Put(ActionButton(L(label), Label(L(label), 13, Ice), click));
            button.Padding = new Thickness(6, 8, 6, 8);
        }
        ActionLink("Создать группу", () =>
        {
            var existing = lib.Routing.Groups.FirstOrDefault(g => g.Automatic && g.Sources.SequenceEqual([source.Id]) &&
                g.Balance && g.Countries.Length == 0 && g.Tags.Length == 0 && g.Protocols.Length == 0 && g.Search.Length == 0);
            if (existing == null)
            {
                string name = SourceTitle(source);
                int index = 2;
                while (lib.Routing.Groups.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    name = $"{SourceTitle(source)} ({index++})";
                lib.Routing.Groups.Add(new RouteGroup { Name = name, Balance = true, Automatic = true, Sources = [source.Id] });
                Save();
                Fabric.React(WaveAction.Save);
            }
            OpenSettings(5);
        });
        ActionLink("Сведения", () => Info(source));
        return card;
    }

    void InspectSourceNode(Server server)
    {
        var source = lib.Owner(server);
        var title = Label($"{SourceTitle(source)}  ·  {server.Protocol}  ·  {CountryName(EffectiveCountry(server))}", 13, Quiet);
        var details = new TextBox
        {
            IsReadOnly = true,
            FlowDirection = FlowDirection.LeftToRight,
            TextWrapping = TextWrapping.Wrap,
            Height = 156,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Visibility = Visibility.Collapsed
        };
        Hint(details, L("Данные профиля"));
        var warning = Label(L(server.Profile.Length > 0
            ? "Профиль может содержать ключи доступа. Не показывайте его посторонним"
            : "Демонстрационный сервер без данных для подключения"), 13, Quiet);
        warning.TextWrapping = TextWrapping.Wrap;
        var controls = new WrapPanel();
        var dialog = Sheet(ServerTitle(server), title, warning.Space(0, 12, 0, 8), details, controls.Space(0, 12));
        if (server.Profile.Length != 0)
        {
            Button toggle = null!;
            toggle = controls.Put(ActionButton(L("Показать профиль"), L("Показать"), () =>
            {
                bool show = details.Visibility != Visibility.Visible;
                details.Text = show ? ProfileImport.Export(server) : "";
                DialogMotion.Show(details, show);
                toggle.Content = L(show ? "Скрыть" : "Показать");
                AutomationProperties.SetName(toggle, L(show ? "Скрыть профиль" : "Показать профиль"));
            }, "Soft").Space(0, 0, 8, 8));
            controls.Put(ActionButton(L("Копировать профиль"), L("Копировать"), () => Copy(server), "Soft").Space(0, 0, 8, 8));
            string action = L(source.Url == null ? "Изменить" : "Дублировать");
            controls.Put(ActionButton(action, action, () =>
            {
                dialog.Close();
                if (lib.Find(server.Id) is not { } current) return;
                if (source.Url == null) EditServer(current);
                else Import(ProfileImport.Export(current));
            }, "Soft").Space(0, 0, 0, 8));
        }
        dialog.ShowDialog();
    }
}
