// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

// The list virtualizes both headings and nodes, including large imported subscriptions.
public sealed class RowHost : Decorator
{
    public RowHost()
    {
        DataContextChanged += (_, e) => Child = e.NewValue is Func<FrameworkElement> make ? make() : null;
    }
}

public partial class MainWindow
{
    readonly List<Server> visible = [];
    readonly HashSet<string> marked = [];
    string? protocol, country, tagFilter;
    bool pinnedOnly, includeHidden;
    readonly Dictionary<string, Func<FrameworkElement>> items = [];
    string? previousSelection, newFavorite;
    string? toggledGroup;
    long selectionChangedAt;
    double selectionOffset;
    bool Filtered => protocol != null || country != null || tagFilter != null || pinnedOnly || includeHidden;
    // Only demo names are UI copy. Imported and renamed profiles may match a translation key.
    internal string ServerTitle(Server s) => preview && s.Profile.Length == 0 && s.Alias == null ? L(s.DisplayTitle) : s.DisplayTitle;
    internal static string SourceTitle(Source source) => source.Url == null && source.Name == "Мои серверы" ? L(source.Name) : source.Title;
    static string CountryName(string code) => CountryFlag.Name(code);
    void TrackSelection()
    {
        if (previousSelection != lib.Selected)
        {
            int before = visible.FindIndex(s => s.Id == previousSelection);
            int after = visible.FindIndex(s => s.Id == lib.Selected);
            selectionChangedAt = before >= 0 && after >= 0 && Motion.GetEnabled(this) ? Environment.TickCount64 : 0;
            selectionOffset = Math.Clamp(before - after, -1, 1) * 18;
            previousSelection = lib.Selected;
        }
    }

    // Selection alone does not affect grouping or order. Refresh just the two
    // realized rows (including duplicates under tags), leaving the scroll anchor
    // and other rows' ping animations in place. Recycled rows re-read lib.Selected.
    void RefreshSelection()
    {
        string? old = previousSelection;
        bool focusRows = Rows.IsKeyboardFocusWithin;
        TrackSelection();
        UpdateHeader();
        Visit(Rows);
        if (focusRows && lib.Selected is { } id) FocusNode(id);

        void Visit(DependencyObject parent)
        {
            if (parent is RowHost row)
            {
                if (row.Child is Grid { Tag: string key } && (key == old || key == lib.Selected)
                    && row.DataContext is Func<FrameworkElement> make) row.Child = make();
                return;
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
                Visit(VisualTreeHelper.GetChild(parent, i));
        }
    }

    void Rebuild()
    {
        if (Rows == null) return;
        TrackSelection();
        bool focusRows = Rows.IsKeyboardFocusWithin;
        var rows = new List<Func<FrameworkElement>>();
        items.Clear(); visible.Clear();
        var sourceView = CurrentSource();
        var needle = Query.Text.Trim();
        bool Match(Server s) => (includeHidden || !s.Hidden) && (!pinnedOnly || s.Pinned)
            && (protocol == null || s.Protocol == protocol) && (country == null || EffectiveCountry(s) == country)
            && (tagFilter == null || EffectiveTags(s).Contains(tagFilter, StringComparer.OrdinalIgnoreCase))
            && (needle.Length == 0 || UiCulture.CompareInfo.IndexOf(
                string.Join(' ', ServerTitle(s), s.Name, s.Protocol, EffectiveCountry(s), CountryName(EffectiveCountry(s)),
                    string.Join(' ', EffectiveTags(s))), needle, CompareOptions.IgnoreCase) >= 0);
        // Grouping by source already walks each server once. Avoid a second full search.
        var all = sourceView != null || lib.Group != GroupBy.Source
            ? (sourceView?.Servers ?? lib.All).Where(Match).ToList() : [];
        Filters.Content = Symbol("filter", 18, Filtered || lib.Order != OrderBy.Manual || lib.Group != GroupBy.Source ? Ice : Quiet);
        void Section(string key, string name, IEnumerable<Server> members, Source? source)
        {
            var set = members.OrderByDescending(s => s.Pinned);
            set = lib.Order switch
            {
                OrderBy.Name => set.ThenBy(ServerTitle, StringComparer.Create(UiCulture, ignoreCase: true)),
                OrderBy.Ping => set.ThenBy(s => pings.GetValueOrDefault(s.Id).Milliseconds ?? int.MaxValue),
                _ => set
            };
            var list = set.ToList();
            if (list.Count == 0) return;
            if (source != null) serverCount += list.Count;
            if (sourceView == null && lib.Group != GroupBy.None)
            {
                bool closed = lib.Collapsed.Contains(key);
                rows.Add(() => Heading(key, name, list, source, closed));
                if (closed) return;
            }
            foreach (var s in list)
            {
                Func<FrameworkElement> make = () => Node(s);
                rows.Add(make); visible.Add(s); items.TryAdd(s.Id, make);
            }
        }
        serverCount = all.Count;
        if (sourceView != null)
        {
            rows.Add(() => SourceSummary(sourceView, all.Count));
            Section("", "", all, null);
        }
        else switch (lib.Group)
        {
            case GroupBy.Source:
                foreach (var src in lib.Sources.OrderByDescending(s => s.Pinned)) Section(src.Id, SourceTitle(src), src.Servers.Where(Match), src);
                break;
            case GroupBy.Tag:
                foreach (var g in all.SelectMany(s => EffectiveTags(s).DefaultIfEmpty(L("Без меток")), (s, t) => (s, t)).GroupBy(x => x.t))
                    Section("tag:" + g.Key, g.Key, g.Select(x => x.s), null);
                break;
            case GroupBy.None: Section("", "", all, null); break;
            default:
                foreach (var g in all.GroupBy(s => lib.Group == GroupBy.Protocol ? s.Protocol : EffectiveCountry(s)))
                    Section(lib.Group + ":" + g.Key, lib.Group == GroupBy.Protocol ? g.Key : CountryName(g.Key), g, null);
                break;
        }
        // A collapsed or filtered profile must never be deleted by a bulk action.
        marked.IntersectWith(items.Keys);
        FooterActions.Visibility = marked.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DialogMotion.Show(BulkActions, marked.Count > 0);
        MarkedCount.Text = $"{L("Выбрано")}: {marked.Count}";
        string? focused = (Keyboard.FocusedElement as Button)?.Tag as string;
        Rows.ItemsSource = rows;
        if (focusRows && (focused ?? lib.Selected) is { } id) FocusNode(id);
        bool has = lib.All.Any();
        DialogMotion.Show(Empty, rows.Count == 0);
        EmptyTitle.Text = L(has ? "Серверы не найдены" : "Добавьте первый сервер");
        EmptyHint.Text = L(has ? "Попробуйте другой запрос или измените фильтры" : "Вставьте ссылку на подписку, откройте файл конфигурации или отсканируйте QR-код");
        EmptyAction.Content = L(has ? "Сбросить фильтры" : "Добавить сервер");
        EmptyAction.Visibility = ActualHeight is > 0 and < 565 ? Visibility.Collapsed : Visibility.Visible;
        UpdateFilterBar();
        Footer();
    }
    Grid Heading(string key, string name, List<Server> list, Source? source, bool closed)
    {
        var grid = Columns(-1, 0, 0);
        grid.Margin = new Thickness(small ? 12 : 20, 2, small ? 12 : 22, 8);
        var title = Columns(24, 0, -1);
        var chevron = title.Put(Symbol(closed ? "right" : "down", 16, Quiet));
        if (key == toggledGroup)
        {
            toggledGroup = null;
            if (Motion.GetEnabled(this)) Motion.Turn(chevron, closed ? 90 : -90);
        }
        if (IsSubscriptionHeader(source))
            title.Put(SubscriptionMonogram.Create(source!.Name, small ? 20 : 23).Space(2, 0, 9), 1);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var top = Columns(-1, 0); top.HorizontalAlignment = HorizontalAlignment.Left;
        top.Put(Label(name, small ? 16 : 18, Ink, true)).ToolTip = name;
        top.Put(Label(list.Count.ToString(), 13, Dim).Space(10, 2), 1);
        text.Children.Add(top);
        if (small && source?.Expiry != null)
            text.Children.Add(SubscriptionExpiry(source));
        title.Put(text, 2);
        var toggle = ActionButton(name, title, () =>
        {
            if (!lib.Collapsed.Add(key)) lib.Collapsed.Remove(key);
            toggledGroup = key;
            Fabric.React(lib.Collapsed.Contains(key) ? WaveAction.Filter : WaveAction.Expand);
            Render(true);
        });
        toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        toggle.Padding = new Thickness(5, 6, 6, 6);
        toggle.Height = small && source?.Expiry != null ? 54 : 43;
        grid.Put(toggle);
        if (!small && source?.Expiry != null)
            grid.Put(SubscriptionExpiry(source).Space(8, 0, 12), 1);
        grid.Put(SourceActions(source, list), 2);
        return grid;
    }

    bool IsSubscriptionHeader(Source? source) => source?.Url != null || preview && source?.Id == "cloud";

    StackPanel SourceActions(Source? source, List<Server> list)
    {
        var bar = Row();
        bool subscription = IsSubscriptionHeader(source);
        if (subscription)
        {
            bar.Put(SourceTaskButton(source!, refresh: true));
            bar.Put(SourceTaskButton(source!, refresh: false));
        }
        var label = source == null ? L("Действия с группой") : F("Действия с источником {0}", SourceTitle(source));
        Button menu = null!;
        menu = IconButton(subscription ? "settings" : "more", label, () => SourceMenu(menu, source, list), small ? 30 : 34);
        if (subscription) menu.MouseEnter += (_, _) =>
        {
            if (Motion.GetEnabled(menu)) Motion.Turn((UIElement)menu.Content, -32);
        };
        bar.Put(menu);
        return bar;
    }
    Grid Node(Server s)
    {
        bool selected = s.Id == lib.Selected, live = s.Id == active?.Id;
        const int menuWidth = 40;
        var holder = Columns(-1, menuWidth);
        holder.Margin = new Thickness(small ? 10 : 21, 1, small ? 10 : 21, 1);
        holder.Height = 50; holder.Tag = s.Id;
        bool ticked = marked.Contains(s.Id);
        if (marked.Count > 0 ? ticked : selected)
        {
            var tint = holder.Put(new Border
            {
                Background = (Brush)FindResource("Selection"),
                BorderBrush = Paint(Appearance.Light ? "#98BED6" : "#36586F"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10)
            });
            Grid.SetColumnSpan(tint, 2);
            // The core can complete a hot switch while the highlight is moving.
            // Continue from its current position after the resulting list refresh.
            long elapsed = Environment.TickCount64 - selectionChangedAt;
            if (marked.Count == 0 && elapsed < 200 && Motion.GetEnabled(this))
            {
                double remaining = Math.Pow(1 - elapsed / 200d, 3);
                Motion.Reveal(tint, selectionOffset * remaining, 1 - .75 * remaining, 200 - (int)elapsed);
            }
        }
        var grid = Columns(small ? 24 : 32, small ? 32 : 40, -1, 0, small ? 74 : 109, small ? 79 : 99);
        var marker = live ? Mint : selected ? Ice : Paint(Appearance.Light ? "#919CAB" : "#535861");
        if (ticked) grid.Put(Symbol("check", 17, Ice));
        else if (selected && connecting != null)
            grid.Put(Symbol("activity", 16, Ice)).ToolTip = L("Подключение…");
        else if (live)
            grid.Put(Symbol("check", 17, Mint)).ToolTip = L("Подключено");
        else
        {
            var dot = grid.Put(new Ellipse { Width = 7, Height = 7, Fill = marker, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            dot.ToolTip = L(selected ? "Выбран" : "Не подключено");
            if (selected && Environment.TickCount64 - selectionChangedAt < 200 && Motion.GetEnabled(this))
                Motion.Grow(dot, .32);
        }
        grid.Put(CountryFlag.Create(EffectiveCountry(s), small ? 20 : 24), 1).HorizontalAlignment = HorizontalAlignment.Left;
        var display = ServerTitle(s);
        var title = Label(display, small ? 14 : 15.5, s.Hidden ? Dim : Ink, selected || live);
        grid.Put(title.Space(0, 0, 8), 2); title.ToolTip = display;
        var extra = Row();
        if (s.Id == lib.Entry) extra.Children.Add(Symbol("link", 16, Ice).Space(0, 0, 8));
        if (s.Pinned && compact)
        {
            var star = extra.Put(Symbol("star", 16, Amber).Space(0, 0, 8));
            star.ToolTip = L("В избранном");
            if (s.Id == newFavorite)
            {
                newFavorite = null;
                if (Motion.GetEnabled(this)) Motion.Grow(star, .25, 210);
            }
        }
        if (!compact && string.Join(" · ", EffectiveTags(s)) is { Length: > 0 } labels)
        {
            var tags = Label(labels, 12, Dim);
            tags.ToolTip = labels;
            tags.MaxWidth = 140;
            extra.Children.Add(tags.Space(0, 0, 12));
        }
        const int pinSlot = 36;
        if (!compact) extra.Margin = new Thickness(0, 0, pinSlot, 0);
        grid.Put(extra, 3);
        var protocolText = Label(s.Protocol.ToUpperInvariant(), small ? 10 : 11, live ? Mint : selected ? Paint(Appearance.Light ? "#135071" : "#B5DCFA") : Quiet, true);
        protocolText.FontWeight = FontWeights.Medium;
        protocolText.TextAlignment = TextAlignment.Center;
        grid.Put(new Border
        {
            Child = protocolText,
            Background = live ? Paint(Appearance.Light ? "#CBEFE0" : "#1A3D38")
                : selected ? Paint(Appearance.Light ? "#C2DFF3" : "#233D50")
                : Paint(Appearance.Light ? "#E5E9EE" : "#202226"),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 3, 2, 3),
            Width = small ? 70 : 84,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        }, 4);
        grid.Put(Reading(s), 5);
        var click = ActionButton(display, grid, () =>
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || marked.Count > 0) ToggleMark(s);
            else if (viewingSources) InspectSourceNode(s);
            else SelectServer(s);
        });
        click.Tag = s.Id;
        click.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        // Keep hover and keyboard focus on the same perimeter as the selected row.
        // The menu still receives input above the padded end of the main button.
        int gap = small ? 2 : 8;
        click.Padding = new Thickness(small ? 2 : 5, 0, menuWidth + gap, 0);
        click.MouseRightButtonUp += (_, e) => { NodeMenu(click, s); e.Handled = true; };
        click.PreviewMouseDoubleClick += (_, e) =>
        {
            if (!viewingSources && e.ChangedButton == MouseButton.Left && Keyboard.Modifiers == ModifierKeys.None && marked.Count == 0 && active == null && !Busy)
            { _ = Start(s); e.Handled = true; }
        };
        click.AllowDrop = true;
        click.PreviewMouseLeftButtonDown += (_, e) => dragStart = e.GetPosition(Rows);
        click.MouseMove += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed && dragStart is Point p && (p - e.GetPosition(Rows)).Length > 8)
            {
                dragStart = null; DragDrop.DoDragDrop(click, new DataObject("Veil.Server", s.Id), DragDropEffects.Move);
            }
        };
        click.Drop += (_, e) =>
        {
            if (e.Data.GetData("Veil.Server") is not string id || id == s.Id || lib.Find(id) is not { } moved) return;
            var src = lib.Owner(s);
            if (!src.Servers.Remove(moved)) return;
            src.Servers.Insert(src.Servers.IndexOf(s), moved); lib.Order = OrderBy.Manual; Render(true);
        };
        holder.Put(click);
        Grid.SetColumnSpan(click, 2);
        if (!compact)
        {
            double right = grid.ColumnDefinitions[4].Width.Value + grid.ColumnDefinitions[5].Width.Value + gap;
            holder.Put(QuickFavorite(holder, s, pinSlot).Space(0, 0, right));
        }
        Button more = null!;
        more = IconButton("more", F("Действия с сервером {0}", display), () => NodeMenu(more, s));
        holder.Put(more, 1);
        return holder;
    }

    Button QuickFavorite(Grid row, Server server, double width)
    {
        string title = L(server.Pinned ? "Убрать из избранного" : "В избранное");
        var star = IconButton("star", title, () =>
        {
            if (lib.Find(server.Id) is { } current) Replace(current, current with { Pinned = !current.Pinned });
        }, width);
        var glyph = Symbol("star", 16, server.Pinned ? Amber : Quiet);
        star.Content = glyph;
        star.HorizontalAlignment = HorizontalAlignment.Right;
        star.Opacity = server.Pinned ? 1 : 0;
        star.IsHitTestVisible = server.Pinned;
        if (server.Pinned)
        {
            if (server.Id == newFavorite)
            {
                newFavorite = null;
                if (Motion.GetEnabled(this)) Motion.Grow(glyph, .25, 210);
            }
            return star;
        }
        void Update()
        {
            bool show = row.IsMouseOver || row.IsKeyboardFocusWithin;
            var old = star.Opacity;
            star.IsHitTestVisible = show;
            star.Opacity = show ? 1 : 0;
            star.BeginAnimation(OpacityProperty, Motion.GetEnabled(star) ? Motion.Tween(old, show ? 1 : 0, 135) : null);
        }
        row.MouseEnter += (_, _) => Update();
        row.MouseLeave += (_, _) => Update();
        row.IsKeyboardFocusWithinChanged += (_, _) => Update();
        return star;
    }
    internal void ToggleMark(Server s)
    {
        if (!items.ContainsKey(s.Id) || lib.Owner(s).Url != null) return;
        if (!marked.Add(s.Id)) marked.Remove(s.Id);
        Rebuild();
    }
    internal void MarkAllVisible()
    {
        marked.UnionWith(lib.Sources.Where(src => src.Url == null).SelectMany(src => src.Servers)
            .Select(s => s.Id).Where(items.ContainsKey));
        Rebuild();
    }
    void ResetMarks(object sender, RoutedEventArgs e)
    {
        marked.Clear();
        Rebuild();
    }
    void DeleteMarked(object sender, RoutedEventArgs e)
    {
        var targets = visible.Where(s => marked.Contains(s.Id)).DistinctBy(s => s.Id).ToArray();
        if (targets.Length == 0 || targets.Any(s => lib.Owner(s).Url != null || Locked(s))) return;
        if (!Confirm(F("Удалить выбранные серверы ({0})?", targets.Length))) return;
        var ids = targets.Select(s => s.Id).ToHashSet();
        foreach (var id in ids) ForgetMeasurement(id);
        foreach (var src in lib.Sources.Where(src => src.Url == null))
            src.Servers.RemoveAll(s => ids.Contains(s.Id));
        lib.Sources.RemoveAll(src => src.Url == null && src.Servers.Count == 0);
        marked.Clear(); lib.Reconcile(); Render(true);
    }
    Point? dragStart;
    void FocusNode(string id)
    {
        if (!items.TryGetValue(id, out var item)) return;
        Rows.ScrollIntoView(item);
        Rows.UpdateLayout();
        if (Rows.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
            row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
    void ListKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Up && e.Key != Key.Down) return;
        var id = (Keyboard.FocusedElement as Button)?.Tag as string;
        int n = visible.FindIndex(s => s.Id == id);
        if (visible.Count > 0) FocusNode(visible[Math.Clamp(n + (e.Key == Key.Down ? 1 : -1), 0, visible.Count - 1)].Id);
        e.Handled = true;
    }
    void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        bool wasEmpty = ClearQuery.Visibility != Visibility.Visible;
        ClearQuery.Visibility = Query.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Fabric.React(WaveAction.Search);
        if (wasEmpty != (Query.Text.Length == 0) && Motion.GetEnabled(this))
        {
            if (wasEmpty) Motion.Grow(ClearQuery);
            else Motion.Reveal(Placeholder, 2, .5);
        }
        Placeholder.Visibility = Query.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        SearchKey.Visibility = Query.Text.Length > 0 || small ? Visibility.Collapsed : Visibility.Visible;
        Rebuild();
    }
    void ResetQuery(object sender, RoutedEventArgs args) { Query.Clear(); Query.Focus(); }
    void ClearFilters()
    {
        protocol = country = tagFilter = null; pinnedOnly = includeHidden = false;
        Query.Clear(); lib.Collapsed.Clear(); Render(true);
        Fabric.React(WaveAction.Filter);
    }
    void EmptyClick(object sender, RoutedEventArgs e)
    {
        if (lib.All.Any()) { ClearFilters(); includeHidden = !lib.All.Any(s => !s.Hidden); Rebuild(); }
        else OpenImport(this, e);
    }
    void KeyPressed(object sender, KeyEventArgs e)
    {
        if (PreferencesWindow is { } prefs) { prefs.OnKey(sender, e); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N: OpenImport(this, new()); break;
                case Key.A when !Query.IsKeyboardFocused: MarkAllVisible(); break;
                case Key.F: Query.Focus(); Query.SelectAll(); break;
                case Key.T: TestAll(this, new()); break;
                case Key.R: RefreshAll(this, new()); break;
                case Key.OemComma: ShowSettings(this, new()); break;
                case Key.V when !Query.IsKeyboardFocused:
                    try { Import(Clipboard.GetText()); } catch { Alert("Не удалось прочитать буфер обмена"); }
                    break;
                default: return;
            }
            e.Handled = true; return;
        }
        if (marked.Count > 0)
        {
            if (e.Key == Key.Escape) { ResetMarks(this, new()); e.Handled = true; return; }
            if (e.Key == Key.Delete && !Query.IsKeyboardFocused) { DeleteMarked(this, new()); e.Handled = true; return; }
            if (e.Key == Key.Return && (Rows.IsKeyboardFocusWithin || Keyboard.FocusedElement is not Button))
            { e.Handled = true; return; }
        }
        if (e.Key == Key.Escape) { if (Query.Text.Length != 0) Query.Clear(); else if (connecting != null) connecting.Cancel(); else DismissNotice(this, new()); e.Handled = true; }
        if (e.Key == Key.Down && Query.IsKeyboardFocused && visible.Count > 0) { FocusNode(visible[0].Id); e.Handled = true; }
        if ((e.Key == Key.Left || e.Key == Key.Right) && (Tun.IsFocused || Proxy.IsFocused))
        {
            SetMode(e.Key == Key.Right); (lib.Tun ? Tun : Proxy).Focus(); e.Handled = true;
        }
        var focused = Keyboard.FocusedElement as Button;
        var candidate = focused?.Tag as string ?? lib.Selected;
        if (e.Key == Key.Return && (focused == null || focused.Tag is string) && visible.FirstOrDefault(s => s.Id == candidate) is { } target)
        {
            if (viewingSources) InspectSourceNode(target);
            else _ = Start(target);
            e.Handled = true;
        }
        if (e.Key == Key.Delete && focused?.Tag is string id && lib.Find(id) is { } row && lib.Owner(row).Url == null)
        { Remove(row); e.Handled = true; }
    }
}
