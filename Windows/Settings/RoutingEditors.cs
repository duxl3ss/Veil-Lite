using System.Windows;
using System.Windows.Controls;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed partial class SettingsWindow
{
    void GroupsPage()
    {
        var s = draft.Routing;
        var mode = Section("Балансировка", "Для групп с автоматическим выбором сервера");
        Pick(mode, "Стратегия", null,
            ["По очереди", "Случайный"],
            Math.Max(0, Array.IndexOf(RoutingConfig.Strategies, s.Strategy)), i => s.Strategy = RoutingConfig.Strategies[i]);
        var groups = Section("Группы серверов", "Объедините серверы и выберите группу в качестве маршрута для правила");
        Command(groups, "Новая группа", "Выберите серверы вручную или задайте условия отбора", "Создать", () =>
        {
            var next = new RouteGroup();
            s.Groups.Add(next);
            editingGroup = next.Id;
            focusRoute = true;
            Redraw();
        });
        foreach (var group in s.Groups)
        {
            bool open = editingGroup == group.Id;
            string title = string.IsNullOrWhiteSpace(group.Name) ? L("Новая группа") : group.Name;
            RouteRow(groups, title, $"{L("Серверов")} {group.Resolve(draft).Length}  ·  " + L(group.Balance ? "Балансировка" : "Ручной выбор"), open,
                () => { editingGroup = open ? null : group.Id; Redraw(); },
                () =>
                {
                    if (s.Rules.Any(r => r.Target == "grp-" + group.Id))
                    {
                        Error("Группа используется в правилах. Сначала измените маршрут");
                        return;
                    }
                    s.Groups.Remove(group);
                    Redraw();
                });
            if (open) EditGroup(groups, group);
        }
    }

    void EditGroup(StackPanel owner, RouteGroup group)
    {
        var form = owner.Put(new StackPanel().Space(0, 4, 0, 12));
        RouteFocus(Field(form, "Название группы", null, group.Name, v => group.Name = v));
        Pick(form, "Состав группы", null, ["Список серверов", "По условиям"], group.Automatic ? 1 : 0,
            i => { group.Automatic = i == 1; Redraw(); });
        var preview = new StackPanel();

        void Refresh()
        {
            var members = group.Resolve(draft);
            preview.Children.Clear();
            if (members.Length == 0)
            {
                Note(preview, "В группе пока нет серверов", Amber);
                return;
            }
            Note(preview, $"{L("Серверов")} · {members.Length}", Ice);
            if (group.Balance)
                Note(preview, string.Join("  ·  ", members.Take(5).Select(host.ServerTitle)) + (members.Length > 5 ? " …" : ""), localize: false);
            else
                Pick(preview, "Выбранный сервер", null, members.Select(host.ServerTitle).ToArray(),
                    Math.Max(0, Array.FindIndex(members, m => m.Id == group.Selected)), i => group.Selected = members[i].Id, localizeItems: false);
        }

        static void Set(List<string> items, string id, bool include)
        {
            if (include) { if (!items.Contains(id)) items.Add(id); }
            else items.Remove(id);
        }

        if (group.Automatic)
        {
            Note(form, "Пустое условие подходит для всех серверов. Несколько значений разделяйте запятой");
            Field(form, "Страны", "Двухбуквенные коды, например NL, DE", string.Join(", ", group.Countries),
                value => { group.Countries = Values(value); Refresh(); });
            Field(form, "Протоколы", null, string.Join(", ", group.Protocols),
                value => { group.Protocols = Values(value); Refresh(); });
            Field(form, "Метки", null, string.Join(", ", group.Tags),
                value => { group.Tags = Values(value); Refresh(); });
            Field(form, "Часть названия", null, group.Search, value => { group.Search = value; Refresh(); });
            Toggle(form, "Исключить скрытые серверы", null, group.ExcludeHidden,
                value => { group.ExcludeHidden = value; Refresh(); });
            if (draft.Sources.Count > 0) Note(form, "Источники · по умолчанию учитываются все");
            foreach (var src in draft.Sources)
                Toggle(form, MainWindow.SourceTitle(src), null, group.Sources.Contains(src.Id),
                    value => { Set(group.Sources, src.Id, value); Refresh(); }, localize: false);
            if (group.Sources.Any(id => !draft.Sources.Any(s => s.Id == id)))
                Command(form, "Есть удалённые источники", null, "Убрать", () =>
                {
                    group.Sources.RemoveAll(id => !draft.Sources.Any(s => s.Id == id));
                    Redraw();
                });
        }
        else
        {
            var matches = new StackPanel();
            var servers = draft.Sources.SelectMany(src => src.Servers.Select(server =>
                (Server: server, Title: host.ServerTitle(server), Source: MainWindow.SourceTitle(src)))).ToArray();
            void Display(string text, int start = 0)
            {
                matches.Children.Clear();
                var result = servers.Where(t => t.Title.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)
                    || t.Source.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var (node, title, source) in result.Skip(start).Take(8))
                    Toggle(matches, title, $"{source}  ·  {node.Protocol}", group.Members.Contains(node.Id),
                        value => { Set(group.Members, node.Id, value); Refresh(); }, localize: false);
                if (start > 0)
                    Command(matches, "Предыдущие серверы", null, "Назад", () => Display(text, start - 8));
                if (result.Length > start + 8)
                    Command(matches, F("Показано {0} из {1}", start + 8, result.Length), null, "Далее", () => Display(text, start + 8));
                if (result.Length == 0) Note(matches, "Серверы не найдены");
            }
            if (servers.Length > 8) Field(form, "Поиск сервера", null, "", value => Display(value));
            form.Put(matches);
            Display("");
        }
        Toggle(form, "Балансировка", "Выбирать сервер по выбранной стратегии", group.Balance,
            value => { group.Balance = value; Refresh(); });
        form.Put(preview);
        Refresh();
        Command(form, "Редактор группы", null, "Свернуть раздел", () => { editingGroup = null; Redraw(); });
    }

    void DnsPage()
    {
        var s = draft.Routing;
        var section = Section("Разрешение имён");
        var resolvers = s.Resolvers;
        Toggle(section, "Обрабатывать DNS через Veil Lite", null, s.DnsEnabled, v =>
        {
            s.DnsEnabled = v;
            if (v && resolvers.Count == 0) AddResolver();
            if (!v) resolvers.RemoveAll(r => string.IsNullOrWhiteSpace(r.Host));
            Redraw();
        });
        if (!s.DnsEnabled)
            Note(section, "Имена будет разрешать DNS-сервер вашей сети", Amber);
        Toggle(section, "Только IPv4", "Отключить IPv6 в туннеле", draft.Ipv4Only, value => draft.Ipv4Only = value);
        Toggle(section, "FakeIP", "Подставлять локальные IP для сопоставления доменов с правилами. Может мешать приложениям с собственным DNS",
            s.FakeDns, value => s.FakeDns = value).IsEnabled = s.DnsEnabled;
        var list = Section("Серверы DNS");
        list.IsEnabled = s.DnsEnabled;
        foreach (var dns in resolvers)
        {
            bool open = dns == editingResolver;
            RouteRow(list, dns.Name, $"{dns.Protocol.ToUpperInvariant()}  ·  {dns.Host}", open,
                () => { editingResolver = open ? null : dns; Redraw(); },
                () =>
                {
                    resolvers.Remove(dns);
                    if (resolvers.Count == 0) s.DnsEnabled = s.FakeDns = false;
                    Redraw();
                });
            if (!open) continue;
            var panel = list.Put(new StackPanel().Space(0, 4, 0, 12));
            Field(panel, "Имя сервера", null, dns.Name, v => dns.Name = v);
            Pick(panel, "Протокол", null, ["HTTPS", "TLS", "UDP", "TCP"],
                Math.Max(0, Array.IndexOf(RouteResolver.Protocols, dns.Protocol)), i =>
                {
                    dns.Protocol = RouteResolver.Protocols[i];
                    Redraw();
                });
            RouteFocus(Field(panel, "Хост или IP", null, dns.Host, v => dns.Host = v));
            var port = Field(panel, "Порт", "Пустое поле оставляет стандартный порт", dns.Port, v => dns.Port = v);
            port.Width = 108;
            port.MaxLength = 5;
            if (dns.IsWeb) Field(panel, "Путь", null, dns.Path, v => dns.Path = v);
            Command(panel, "Редактор DNS", null, "Свернуть раздел", () => { editingResolver = null; Redraw(); });
        }
        void AddResolver()
        {
            int number = 1;
            while (resolvers.Any(d => d.Name == $"dns-{number}")) number++;
            editingResolver = new RouteResolver { Name = $"dns-{number}" };
            resolvers.Add(editingResolver);
            focusRoute = true;
        }
        Command(list, "Свой сервер DNS", null, "Добавить", () => { AddResolver(); Redraw(); });
    }
}
