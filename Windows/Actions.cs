using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public partial class MainWindow
{
    void OpenImport(object sender, RoutedEventArgs e) => Import("");
    void Import(string text)
    {
        Fabric.React(WaveAction.Expand);
        var dialog = new ImportWindow(text) { Owner = this };
        Motion.Follow(dialog, this);
        if (dialog.ShowDialog() == true && dialog.Result is { } source)
        {
            try
            {
                lib.Add(source);
                if (!Busy && active == null) lib.Selected = lib.All.LastOrDefault(s => s.Profile == source.Servers[0].Profile)?.Id;
                ClearFilters();
                Fabric.React(WaveAction.Save);
                Record("Добавлено серверов: {0}", source.Servers.Count);
            }
            catch (Exception ex) { Alert(Safe(ex)); }
        }
    }

    sealed class Menu
    {
        readonly Popup fly;
        readonly StackPanel options = new();
        public Menu(Button button, bool atPointer = false)
        {
            var border = new Border
            {
                FlowDirection = button.FlowDirection,
                Background = (Brush)button.FindResource("Panel"),
                BorderBrush = (Brush)button.FindResource("Edge"),
                BorderThickness = new(1),
                CornerRadius = new(12),
                Padding = new(6),
                Child = new ScrollViewer { Content = options, MaxHeight = 390, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
            };
            TextElement.SetFontFamily(border, button.FontFamily);
            Motion.Follow(border, button);
            fly = new Popup
            {
                PlacementTarget = button,
                Child = border,
                Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Bottom,
                HorizontalOffset = atPointer || button.FlowDirection == FlowDirection.RightToLeft ? 0 : button.ActualWidth - 243,
                VerticalOffset = 4,
                AllowsTransparency = true,
                StaysOpen = false
            };
            border.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { fly.IsOpen = false; e.Handled = true; }
                if (e.Key is Key.Down or Key.Up)
                {
                    (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(e.Key == Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                    e.Handled = true;
                }
            };
            KeyboardNavigation.SetTabNavigation(border, KeyboardNavigationMode.Cycle);
            fly.Opened += (_, _) =>
            {
                if (Motion.GetEnabled(border)) Motion.Reveal(border, -5, .15, 155);
            };
            fly.Closed += (_, _) => button.Focus();
        }
        public void Add(string name, Action handler, bool selected = false, bool danger = false, bool enabled = true)
        {
            var layout = Columns(-1, 20);
            var caption = layout.Put(Label(name, 14, danger ? Red : selected ? Ice : Ink));
            caption.TextWrapping = TextWrapping.Wrap;
            caption.MaxHeight = 48;
            if (selected)
            {
                var check = layout.Put(Symbol("check", 16, Ice), 1);
                check.Loaded += (_, _) => { if (Motion.GetEnabled(check)) Motion.Grow(check, .4); };
            }
            var button = ActionButton(name, layout, () => { fly.IsOpen = false; handler(); });
            button.IsEnabled = enabled;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Width = 228;
            button.MinHeight = 35;
            button.Height = double.NaN;
            options.Children.Add(button);
        }
        public void Header(string title) => options.Children.Add(Label(Strings.L(title), 12, Quiet, true).Space(10, 9, 0, 4));
        public void Open() { fly.IsOpen = true; options.Dispatcher.InvokeAsync(() => options.Children.OfType<Button>().FirstOrDefault(b => b.IsEnabled)?.Focus()); }
    }
    void FilterList(object sender, RoutedEventArgs e)
    {
        Fabric.React(WaveAction.Filter);
        var menu = new Menu(Filters);
        void Change(Action change)
        {
            change();
            Render(true);
            Fabric.React(WaveAction.Filter);
            if (Motion.GetEnabled(this)) Motion.Reveal(Rows, 4, .58);
        }
        menu.Header("Показать");
        menu.Add(L("Все серверы"), ClearFilters, !Filtered);
        menu.Add(L("Только избранные"), () => Change(() => pinnedOnly = !pinnedOnly), pinnedOnly);
        menu.Add(L("Включая скрытые"), () => Change(() => includeHidden = !includeHidden), includeHidden);
        menu.Header("Сортировка");
        foreach (var (name, order) in new[] { (L("Вручную"), OrderBy.Manual), (L("По названию"), OrderBy.Name), (L("По задержке"), OrderBy.Ping) })
            menu.Add(name, () => Change(() => lib.Order = order), lib.Order == order);
        menu.Header("Группировка");
        foreach (var (name, g) in new[] { (L("По подписке"), GroupBy.Source), (L("По стране"), GroupBy.Country), (L("По протоколу"), GroupBy.Protocol), (L("По меткам"), GroupBy.Tag), (L("Без групп"), GroupBy.None) })
            menu.Add(name, () => Change(() => lib.Group = g), lib.Group == g);
        menu.Header("Протокол");
        foreach (var p in lib.All.Select(s => s.Protocol).Distinct().Order())
            menu.Add(p, () => Change(() => protocol = protocol == p ? null : p), protocol == p);
        menu.Header("Страна");
        foreach (var c in lib.All.Select(EffectiveCountry).Distinct().Order())
            menu.Add(CountryName(c), () => Change(() => country = country == c ? null : c), country == c);
        var tags = lib.All.SelectMany(EffectiveTags).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        if (tags.Count > 0) menu.Header("Метки");
        foreach (var tag in tags)
            menu.Add(tag, () => Change(() => tagFilter = tagFilter == tag ? null : tag), tagFilter == tag);
        menu.Open();
    }
    void PickEntry(object sender, RoutedEventArgs e)
    {
        var m = new Menu(Route);
        m.Header("Вход в цепочку");
        m.Add(L("Без промежуточного узла"), () => SetEntry(null), lib.Entry == null);
        foreach (var s in lib.All.Where(s => !s.Hidden && s.Id != lib.Selected))
            m.Add(ServerTitle(s), () => SetEntry(s.Id), lib.Entry == s.Id);
        if (lib.All.Count() < 2) m.Add(L("Добавить сервер…"), () => Import(""));
        m.Open();
    }
    void SetEntry(string? id)
    {
        if (Busy) return;
        if (id != null && id == lib.Selected) { Alert("Выберите другой сервер выхода"); return; }
        if (active != null && VpnEngine.ValidationError(active, lib.Tun, lib.Find(id)) is { } error)
        { Alert(error); return; }
        if (lib.Entry != id && !preview) { testing?.Cancel(); ClearMeasurements(); }
        lib.Entry = id; engine.Configure(lib); Render(true);
        Fabric.React(WaveAction.Chain);
        if (Motion.GetEnabled(this)) Motion.Turn((UIElement)Route.Content, -30);
        if (active != null) _ = Start(lib.Find(active.Id) ?? active);
    }
    void SourceMenu(Button button, Source? source, List<Server> list)
    {
        var m = new Menu(button);
        if (source?.Url != null)
        {
            m.Add(L("Настройки"), () => EditSource(source));
            AddSourceTask(m, source, refresh: true);
            AddSourceTask(m, source, refresh: false);
        }
        else m.Add(L("Проверить пинг"), () => _ = Ping(CurrentPingTargets(lib, list)), enabled: testing == null);
        if (source != null)
        {
            if (source.Url != null)
            {
                m.Add(L("Скопировать ссылку"), () =>
                {
                    try { Clipboard.SetText(source.Url); Alert("Ссылка скопирована. Не передавайте её посторонним", false); }
                    catch { Alert("Не удалось скопировать ссылку"); }
                });
            }
            else m.Add(L("Выбрать все"), MarkAllVisible);
            m.Add(L("Сведения"), () => Info(source));
            int position = lib.Sources.IndexOf(source);
            if (position > 0) m.Add(L("Переместить выше"), () => MoveSource(source, -1));
            if (position < lib.Sources.Count - 1) m.Add(L("Переместить ниже"), () => MoveSource(source, 1));
            if (source.Url != null) m.Add(L("Удалить подписку"), () =>
            {
                if (Busy || source.Servers.Any(s => s.Id == active?.Id || s.Id == lib.Entry))
                { Alert("Сначала отключите соединение и исключите серверы подписки из цепочки"); return; }
                if (!Confirm(F("Удалить подписку «{0}» и её серверы?", SourceTitle(source)))) return;
                var latest = lib.Sources.FirstOrDefault(item => item.Id == source.Id);
                if (latest == null) return;
                if (testingSource == latest.Id) testing?.Cancel();
                if (refreshingSource == latest.Id) refreshing?.Cancel();
                foreach (var server in latest.Servers) ForgetMeasurement(server.Id);
                lib.Sources.Remove(latest);
                lib.Collapsed.Remove(latest.Id);
                lib.Reconcile(); Render(true);
            }, danger: true);
        }
        m.Open();
    }
    void MoveSource(Source source, int step)
    {
        int position = lib.Sources.FindIndex(item => item.Id == source.Id);
        if (position < 0 || position + step < 0 || position + step >= lib.Sources.Count) return;
        source = lib.Sources[position];
        lib.Sources.RemoveAt(position);
        lib.Sources.Insert(position + step, source);
        Render(true);
    }

    // A group menu can outlive a subscription refresh. Preserve its ordering and
    // selection, but never probe an old address or include a deleted server.
    internal static List<Server> CurrentPingTargets(Library library, List<Server> displayed)
    {
        var current = library.All.ToDictionary(server => server.Id);
        var result = new List<Server>(displayed.Count);
        foreach (var row in displayed)
            if (current.Remove(row.Id, out var server)) result.Add(server);
        return result;
    }

    void NodeMenu(Button button, Server s)
    {
        var m = new Menu(button, button.Tag != null);
        void Add(string label, Action<Server> action, bool selected = false, bool enabled = true) =>
            m.Add(label, () => { if (lib.Find(s.Id) is { } current) action(current); }, selected, enabled: enabled);
        Add(active?.Id == s.Id ? L("Отключить") : L("Подключить"), node => { if (active?.Id == node.Id) _ = Stop(); else _ = Start(node); });
        Add(s.Pinned ? L("Убрать из избранного") : L("В избранное"), node => Replace(node, node with { Pinned = !node.Pinned }), s.Pinned);
        Add(L("Проверить пинг"), node => _ = Ping([node]), enabled: testing == null);
        if (s.Id != lib.Selected) Add(L("Вход в цепочку"), node => SetEntry(lib.Entry == node.Id ? null : node.Id), lib.Entry == s.Id);
        Add(L("Имя и метки…"), Rename);
        Add(s.Hidden ? L("Показать") : L("Скрыть"), node => { if (!Locked(node)) Replace(node, node with { Hidden = !node.Hidden }); });
        if (s.Profile.Length != 0)
        {
            Add(L("Скопировать профиль"), Copy);
            Add(L("Показать QR-код"), Qr);
            Add(L("Дублировать…"), node => Import(ProfileImport.Export(node)));
        }
        if (lib.Owner(s).Url == null)
        {
            if (s.Profile.Length != 0) m.Add(L("Изменить профиль…"), () => EditServer(s));
            m.Add(marked.Contains(s.Id) ? L("Снять отметку") : L("Выбрать для удаления"), () => ToggleMark(s), marked.Contains(s.Id));
            m.Add(L("Удалить сервер"), () => Remove(s), danger: true);
        }
        m.Open();
    }
    bool Locked(Server s)
    {
        if (!Busy && s.Id != active?.Id && s.Id != lib.Entry) return false;
        Alert("Сервер используется. Отключите соединение или уберите узел из цепочки");
        return true;
    }
    void EditServer(Server s)
    {
        if (Locked(s)) return;
        var dialog = new ImportWindow(ProfileImport.Export(s), edit: true, title: s.Title) { Owner = this };
        Motion.Follow(dialog, this);
        if (dialog.ShowDialog() != true || dialog.Result?.Servers is not [var edited]) return;
        if (lib.Find(s.Id) is not { } actual || Locked(actual)) return;
        ForgetMeasurement(s.Id);
        Replace(actual, edited with { Id = actual.Id, Alias = actual.Alias == null ? null : edited.Name, Pinned = actual.Pinned, Tags = actual.Tags, Hidden = actual.Hidden });
    }
    void Remove(Server s)
    {
        if (Locked(s) || !Confirm(F("Удалить сервер «{0}»?", ServerTitle(s)))) return;
        var source = lib.Owner(s);
        ForgetMeasurement(s.Id);
        source.Servers.Remove(s);
        if (source.Servers.Count == 0) lib.Sources.Remove(source);
        lib.Reconcile(); Render(true);
    }
    void Replace(Server before, Server after)
    {
        if (lib.Find(before.Id) is not { } actual) return;
        if (before.Pinned != after.Pinned)
        {
            newFavorite = after.Pinned ? before.Id : null;
            Fabric.React(after.Pinned ? WaveAction.Save : WaveAction.Filter);
        }
        var list = lib.Owner(actual).Servers;
        list[list.IndexOf(actual)] = after;
        if (active?.Id == actual.Id) active = after;
        lib.Reconcile(); Render(true);
    }
    void Copy(Server s)
    {
        try { Clipboard.SetText(ProfileImport.Export(s)); Alert("Профиль скопирован. Не передавайте его посторонним", false); }
        catch { Alert("Не удалось скопировать профиль"); }
    }
    Window Sheet(string title, params FrameworkElement[] controls)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window
        {
            Owner = this, FlowDirection = Appearance.Direction, Language = Language,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(420, ActualWidth - 12),
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            Style = (Style)FindResource("Surface"),
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Title = title,
            Content = new Border { BorderBrush = Paint("#373A41"), BorderThickness = new(1), Child = panel }
        };
        Motion.Follow(dialog, this);
        dialog.Loaded += (_, _) => { if (Motion.GetEnabled(dialog)) Motion.Reveal(panel, 6, .35); };
        var header = Columns(-1, 34);
        header.Put(Label(title, 19, Ink, true)); header.Put(IconButton("close", L("Закрыть"), dialog.Close, 34), 1);
        panel.Put(header.Space(0, 0, 0, 10));
        foreach (var item in controls) panel.Put(item);
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        return dialog;
    }
    bool Confirm(string message)
    {
        var text = Label(message); text.TextWrapping = TextWrapping.Wrap;
        var ok = new Button { Content = L("Удалить"), Foreground = Red, IsDefault = false };
        var cancel = new Button { Content = L("Отмена"), IsCancel = true };
        var box = Sheet(L("Подтверждение"), text, Row(cancel, ok).Space(0, 18));
        ok.Click += (_, _) => box.DialogResult = true;
        return box.ShowDialog() == true;
    }
    void Info(Source s)
    {
        Sheet(SourceTitle(s), Label($"{L("Серверов")}: {s.Servers.Count}").Space(0, 0, 0, 8),
            Label(s.Expiry is { } date ? F("Действует до {0}", date.ToLocalTime().ToString("D", Strings.UiCulture)) : "", 13, Quiet).Space(0, 10)).ShowDialog();
    }
    void Rename(Server s)
    {
        var title = new TextBox { Text = s.Title, MaxLength = 120 };
        var tags = new TextBox { Text = string.Join(", ", s.Tags), MaxLength = 400 };
        var save = new Button { Content = L("Сохранить"), IsDefault = true, Style = (Style)FindResource("White") };
        var d = Sheet(L("Имя и метки"), Label(L("Название"), 13, Quiet).Space(0, 0, 0, 6), title,
            Label(L("Метки через запятую"), 13, Quiet).Space(0, 12, 0, 6), tags, save.Space(0, 18));
        save.Click += (_, _) => d.DialogResult = true;
        if (d.ShowDialog() == true && lib.Find(s.Id) is { } latest)
            Replace(latest, latest with { Alias = title.Text.Trim(), Tags = tags.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToArray() });
    }
    void Qr(Server s)
    {
        try
        {
            var image = QrCodec.Render(ProfileImport.Export(s));
            var write = new Button { Content = L("Сохранить PNG"), Style = (Style)FindResource("Soft") };
            var dialog = Sheet(L("QR-код сервера"), new Image { FlowDirection = FlowDirection.LeftToRight, Source = image, Width = 270, Height = 270 }, write.Space(0, 16));
            write.Click += (_, _) =>
            {
                var chooser = new SaveFileDialog { Filter = "PNG|*.png", FileName = "VeilLite.png" };
                if (chooser.ShowDialog(dialog) != true) return;
                try
                {
                    var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                    using var output = chooser.OpenFile(); encoder.Save(output);
                }
                catch { dialog.Close(); Alert("Не удалось записать изображение"); }
            };
            dialog.ShowDialog();
        }
        catch { Alert("Этот профиль слишком велик для QR-кода"); }
    }
    void RefreshAll(object sender, RoutedEventArgs e)
    {
        if (refreshing != null) refreshing.Cancel();
        else _ = Refresh(lib.Sources.Where(s => s.Url != null).ToArray());
    }

    async Task Refresh(Source[] sources, string? sourceId = null)
    {
        if (refreshing != null) return;
        if (preview || sources.Length == 0)
        {
            Alert(preview ? "Демонстрационная подписка не обновляется" : "Нет подписок для обновления", false);
            return;
        }
        using var cts = new CancellationTokenSource();
        refreshCount = sources.Length; refreshedCount = 0;
        refreshing = cts; refreshingSource = sourceId;
        SourceTasksChanged?.Invoke(); Footer(); UpdateWave();
        int updated = 0;
        try
        {
            foreach (var s in sources)
            {
                cts.Token.ThrowIfCancellationRequested();
                try
                {
                    var source = lib.Sources.FirstOrDefault(src => src.Id == s.Id && src.Url == s.Url);
                    if (source == null) continue;
                    // Reconciliation runs off the dispatcher. Do not enumerate a list
                    // that the UI can still modify through rename, pin or hide.
                    var requested = source with { Servers = [.. source.Servers] };
                    var current = await ProfileImport.RefreshAsync(requested, cts.Token);
                    if (cts.IsCancellationRequested || exiting) return;
                    var index = lib.Sources.FindIndex(other => other.Id == s.Id);
                    if (index < 0 || lib.Sources[index].Url != s.Url || Busy) continue;
                    var latest = lib.Sources[index];
                    var profiles = current.Servers.ToDictionary(server => server.Id, server => server.Profile);
                    if (latest.Servers.Any(n => (n.Id == lib.Entry || n.Id == active?.Id) && !profiles.ContainsKey(n.Id)))
                        continue;
                    if (latest.Servers.Any(n => n.Id == active?.Id && profiles[n.Id] != n.Profile))
                        Record("Изменения профиля применятся при следующем подключении");
                    foreach (var old in latest.Servers)
                        if (profiles.GetValueOrDefault(old.Id) != old.Profile) ForgetMeasurement(old.Id);
                    lib.Sources[index] = ProfileImport.MergePreferences(requested, latest, current); updated++;
                    lib.Reconcile(); Render(true);
                }
                catch (Exception) { cts.Token.ThrowIfCancellationRequested(); Record("Не удалось обновить подписку"); }
                finally
                {
                    if (!cts.IsCancellationRequested) { refreshedCount++; UpdateCount(); }
                }
            }
            Alert("Обновлено подписок: {0} из {1}", updated != sources.Length, updated, sources.Length);
        }
        catch (OperationCanceledException) { }
        finally
        {
            refreshing = null; refreshingSource = null;
            SourceTasksChanged?.Invoke(); Footer(); UpdateWave();
            if (cts.IsCancellationRequested) Fabric.React(WaveAction.Cancel);
            else if (updated == sources.Length) Fabric.React(WaveAction.Save);
        }
    }
    void TestAll(object sender, RoutedEventArgs e)
    {
        if (testing != null) testing.Cancel();
        else _ = Ping(visible.Count == 0 ? lib.All.ToList() : visible.DistinctBy(s => s.Id).ToList());
    }

    async Task Ping(List<Server> nodes, string? sourceId = null)
    {
        if (testing != null || nodes.Count == 0) return;
        using var cts = new CancellationTokenSource();
        testing = cts; testingSource = sourceId;
        SourceTasksChanged?.Invoke();
        StartMeasurements(nodes);
        try
        {
            if (preview)
            {
                // In the preview the readings are examples. Never probe a sample endpoint.
                foreach (var node in nodes)
                {
                    await Task.Delay(170, cts.Token);
                    if (pendingPings.Contains(node.Id)) Measurement(node.Id, pings.GetValueOrDefault(node.Id));
                }
                return;
            }
            var queue = new Queue<Server>(nodes);
            long yieldAt = Environment.TickCount64 + 12;
            async Task Worker()
            {
                while (queue.TryDequeue(out var node))
                {
                    // Even a long batch of synchronously failing probes must leave room for Cancel.
                    if (Environment.TickCount64 >= yieldAt)
                    {
                        await Dispatcher.Yield(DispatcherPriority.Background);
                        yieldAt = Environment.TickCount64 + 12;
                    }
                    cts.Token.ThrowIfCancellationRequested();
                    if (!pendingPings.Contains(node.Id)) continue;
                    var sample = await engine.MeasureLatencyAsync(node, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();
                    // A refresh, edit or deletion may have invalidated this endpoint in flight.
                    if (pendingPings.Contains(node.Id)) Measurement(node.Id, sample);
                }
            }
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Worker()));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Alert(Safe(ex)); }
        finally
        {
            EndMeasurements();
            testingSource = null;
            SourceTasksChanged?.Invoke();
            if (cts.IsCancellationRequested) Fabric.React(WaveAction.Cancel);
        }
    }
}
