using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Veil.Windows.Tests;

internal static class RoutingWindowTests
{
    internal static void Run(MainWindow host)
    {
        if (!host.IsPreview) throw new InvalidOperationException("Use an isolated preview window");
        host.OpenSettings(4);
        var window = host.PreferencesWindow!;
        try
        {
            var draft = window.Draft;
            var routes = draft.Routing;
            Check(window.CurrentPage == 4 && routes.Rules.Count == 0, "Open routing");
            Find<ComboBox>("Шаблон").SelectedIndex = 4;
            Click("Новое правило");
            Check(routes.Rules.Single() is { Network: "udp", Port: "443", Target: "block" }, "QUIC template");
            var ports = Find<TextBox>("Порты");
            ports.Text = "65536";
            window.Commit();
            Check(window.IsVisible && window.Notice.Text.Length > 0, "Bad port keeps the editor open");
            ports.Text = "443,8000-8100";
            Check(RoutingConfig.Validate(draft) == null, "Fixed range");
            Click("YouTube");
            Check(routes.Rules.Count == 2, "Quick rule");
            Click("Выше · YouTube");
            Check(routes.Rules[0].Name == "YouTube", "Change order");
            Click("YouTube");
            // The first button named YouTube expands the rule. Remove it by its explicit action.
            Click("Удалить · YouTube");
            Check(routes.Rules.Single().Network == "udp", "Remove targeted rule");
            Check(!Children(window.Form).OfType<Button>().Any(b => AutomationProperties.GetName(b)
                is "Списки сообщества" or "Загрузить базы"), "Offline routing has no download controls");

            window.ShowPage(5);
            Click("Новая группа");
            Find<TextBox>("Название группы").Text = "Европа";
            Find<ComboBox>("Состав группы").SelectedIndex = 1;
            Find<TextBox>("Страны").Text = "NL, DE";
            var group = routes.Groups.Single();
            Check(group.Resolve(draft).Length == 2, "Live automatic membership");
            Find<CheckBox>("Балансировка").IsChecked = true;
            Check(group.Balance, "Load balancing");
            window.ShowPage(4);
            Click("Блокировать QUIC");
            var target = Find<ComboBox>("Маршрут");
            target.SelectedIndex = 3;
            Check(routes.Rules.Single().Target == "grp-" + group.Id, "Group target");
            window.ShowPage(5);
            Click("Удалить · Европа");
            Check(window.Notice.Text.Length > 0 && routes.Groups.Count == 1, "Protect referenced group");

            window.ShowPage(6);
            Check(routes.Resolvers.Count == 0 && !routes.DnsEnabled, "Opening DNS does not change settings");
            Find<CheckBox>("Обрабатывать DNS через Veil Lite").IsChecked = true;
            Check(routes.Resolvers is [{ Host.Length: 0 }] && RoutingConfig.Validate(draft) != null,
                "Enabling DNS requires a user-supplied resolver");
            Find<TextBox>("Хост или IP").Text = "dns.example.test";
            Find<ComboBox>("Протокол").SelectedIndex = 1;
            Find<TextBox>("Порт").Text = "853";
            Find<CheckBox>("FakeIP").IsChecked = true;
            Check(routes.Resolvers[0].Address() == "tls://dns.example.test:853" && routes.FakeDns, "Resolver editor");
            Click("Удалить · dns-1");
            Check(routes.Resolvers.Count == 0 && !routes.DnsEnabled && !routes.FakeDns &&
                RoutingConfig.Validate(draft) == null, "Deleting the last resolver restores system DNS");
        }
        finally { window.Close(); }
        Check(host.PreferencesWindow == null, "Close settings");
        host.OpenSettings(4);
        var again = host.PreferencesWindow!;
        try
        {
            var routes = again.Draft.Routing;
            Check(routes.Rules.Count == 0 && routes.Groups.Count == 0 && routes.Resolvers.Count == 0, "Discard edits");
        }
        finally { again.Close(); }

        T Find<T>(string name) where T : Control => Children(window.Form).OfType<T>()
            .FirstOrDefault(c => AutomationProperties.GetName(c) == name)
            ?? throw new InvalidOperationException($"Missing settings control: {name}");

        void Click(string name)
        {
            var button = Find<Button>(name);
            Check(button.IsEnabled, name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
    }

    static IEnumerable<DependencyObject> Children(DependencyObject node)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var element in Children(child)) yield return element;
        }
    }

    static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Routing window: {scenario}");
    }
}
