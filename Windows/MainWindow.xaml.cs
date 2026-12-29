using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public partial class MainWindow : Window
{
    readonly Library lib;
    readonly bool preview;
    readonly Vault vault = Vault.Default;
    readonly VpnEngine engine = new();
    readonly Dictionary<string, LatencySample> pings = [];
    // Keep keys and arguments separate so existing entries follow language changes.
    sealed record LogEntry(DateTime Time, string Key, object?[] Arguments)
    {
        public string Message => Arguments.Length == 0 ? L(Key) : F(Key, Arguments);
        public string Line => $"{Time:HH:mm:ss}   {Message}";
    }
    readonly List<LogEntry> log = [];
    LogEntry? noticeEntry;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    Forms.NotifyIcon? tray;
    System.Drawing.Icon? icon;
    Server? active;
    CancellationTokenSource? connecting, testing, refreshing;
    DateTime connectedAt;
    bool recovering, stopping, started, exiting, allowClose, compact, small;
    Server? TargetServer => lib.Find(lib.Selected);
    bool Busy => recovering || stopping || connecting != null;

    internal MainWindow(Library profiles, bool preview)
    {
        lib = profiles; this.preview = preview;
        Appearance.Apply(lib.General);
        InitializeComponent();
        if (!preview) ShowInTaskbar = !lib.General.HideTaskbar;
        IsVisibleChanged += (_, _) => { SyncMotion(); SyncTimer(); };
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= SystemPreferencesChanged;
        Brand.Data = Logo;
        BindFeedback();
        foreach (var (glyph, name, action) in new (string, string, Action)[]{
            ("min","Свернуть",()=>WindowState=WindowState.Minimized),
            ("max","Развернуть",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized),
            ("close","Закрыть",Close)})
        {
            var b = IconButton(glyph, L(name), action, 46);
            b.Content = Symbol(glyph, 14, Ink); b.Height = 38;
            ChromeButtons.Children.Add(b);
        }
        StateChanged += (_, _) =>
        {
            SyncMotion();
            SyncTimer();
            bool full = WindowState == WindowState.Maximized;
            Frame.Margin = new Thickness(full ? 7 : 0);
            var b = (Button)ChromeButtons.Children[1];
            b.Content = Symbol(full ? "restore" : "max", 14, Ink);
            Hint(b, L(full ? "Восстановить" : "Развернуть"));
        };
        engine.Faulted += reason => Dispatcher.InvokeAsync(() =>
        {
            active = null; NotifyConnection(false); Alert(reason); Render();
        });
        timer.Tick += (_, _) => { if (active != null) UpdateTime(); };
        lib.Reconcile();
        engine.Configure(lib);
        if (preview)
        {
            int[] delays = [24, 32, 41, 76, 182, 386];
            foreach (var pair in lib.All.Zip(delays)) pings[pair.First.Id] = new(pair.Second, lib.PingMode);
        }
        Rows.PreviewKeyDown += ListKeys;
        Loaded += LoadWindow;
        SourceInitialized += (_, _) =>
        {
            if (!Environment.GetCommandLineArgs().Contains("--capture"))
            {
                Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
                Width = Math.Min(Width, SystemParameters.WorkArea.Width - 20);
            }
        };
        RefreshChrome();
    }

    void LocalizeChrome()
    {
        Hint((Button)ChromeButtons.Children[0], L("Свернуть"));
        Hint((Button)ChromeButtons.Children[1], L(WindowState == WindowState.Maximized ? "Восстановить" : "Развернуть"));
        Hint((Button)ChromeButtons.Children[2], L("Закрыть"));
        Proxy.ToolTip = L("Системный прокси для поддерживающих его приложений");
        Tun.ToolTip = L("Туннель для всех приложений");
        Hint(Dismiss, L("Закрыть сообщение"));
        AutomationProperties.SetName(Query, Placeholder.Text);
        Hint(ClearQuery, L("Очистить поиск"));
        AutomationProperties.SetName(Rows, L("Серверы"));
        DescribeTask(Add, "Добавить сервер или подписку", "Ctrl+N");
        RemoveMarked.Content = L("Удалить");
        Unmark.Content = L("Отмена");
        DescribeTask(RemoveMarked, "Удалить отмеченные серверы", "Del");
        DescribeTask(Unmark, "Снять отметки", "Esc");
        if (noticeEntry != null) Message.Text = noticeEntry.Message;
    }

    async void LoadWindow(object sender, RoutedEventArgs args)
    {
        if (started) return;
        started = true;
        if (ServerScroller(Rows) is { } list) _ = new WheelMotion(list);
        SystemParameters.StaticPropertyChanged += SystemPreferencesChanged;
        SyncMotion();
        if (preview) return;
        SetupTray();
        SyncReleases();
        try { recovering = true; UpdateHeader(); await engine.RecoverAsync(); }
        catch (Exception ex) { Alert(Safe(ex)); return; }
        finally { recovering = false; UpdateHeader(); }
        if (lib.ConnectOnStart && TargetServer != null && !exiting) await Start(TargetServer);
    }

    void SetupTray()
    {
        icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        tray = new Forms.NotifyIcon { Icon = icon, Text = App.DisplayName, Visible = lib.General.ShowTray };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Restore(); };
        var menu = new Forms.ContextMenuStrip();
        menu.Opening += (_, args) =>
        {
            while (menu.Items.Count > 0)
            {
                var previous = menu.Items[0];
                menu.Items.RemoveAt(0);
                previous.Dispose();
            }
            menu.RightToLeft = Strings.Current == "ar" ? Forms.RightToLeft.Yes : Forms.RightToLeft.No;
            menu.Items.Add(L("Открыть Veil Lite"), null, (_, _) => Restore());
            menu.Items.Add(L(active == null ? "Подключить" : "Отключить"), null, (_, _) => Toggle(this, new())).Enabled = !Busy;
            var servers = new Forms.ToolStripMenuItem(L("Серверы"));
            foreach (var s in lib.All.Where(s => !s.Hidden).OrderByDescending(s => s.Pinned).Take(50))
            {
                var item = new Forms.ToolStripMenuItem(ServerTitle(s).Replace("&", "&&")) { Checked = s.Id == lib.Selected };
                item.Click += (_, _) => SelectServer(s);
                servers.DropDownItems.Add(item);
            }
            menu.Items.Add(servers);
            menu.Items.Add(L("Выход"), null, (_, _) => { quit = true; Close(); });
            args.Cancel = false;
        };
        tray.ContextMenuStrip = menu;
    }
    internal void Restore()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    async void Save()
    {
        if (preview) return;
        try
        {
            if (exiting) vault.Save(lib);
            else await vault.SaveAsync(lib);
        }
        catch { Alert("Не удалось сохранить данные профиля в Windows"); }
    }
    void Render(bool persist = false)
    {
        if (persist) Save();
        UpdateHeader();
        Rebuild();
    }
    void Alert(string text, bool failure = true, params object?[] values)
    {
        noticeEntry = Record(text, values);
        Message.Text = noticeEntry.Message;
        Message.Foreground = failure ? Red : Ink;
        NoticeIcon.Content = Symbol(failure ? "warning" : "info", 17, failure ? Coral : Ice);
        Notice.Background = Paint(Appearance.Light ? failure ? "#FFE7E8" : "#DEEEF9" : failure ? "#311F25" : "#1C2A35");
        if (failure) Fabric.React(WaveAction.Error);
        Notice.Visibility = Visibility.Visible;
        if (Motion.GetEnabled(this)) Motion.Reveal(Notice, -4);
        if (!IsVisible && failure && !exiting) Restore();
    }
    LogEntry Record(string line, params object?[] values)
    {
        var entry = new LogEntry(DateTime.Now, line, values);
        log.Add(entry);
        if (log.Count > 250) log.RemoveAt(0);
        return entry;
    }
    static string Safe(Exception error) => error switch
    {
        InvalidDataException or EngineFailure => error.Message,
        OperationCanceledException => "Время ожидания истекло",
        _ => "Операция не выполнена. Проверьте данные и соединение"
    };
    void DismissNotice(object sender, RoutedEventArgs args) => Notice.Visibility = Visibility.Collapsed;
    void WindowResized(object sender, SizeChangedEventArgs e)
    {
        if (!IsInitialized) return;
        var changed = compact != (ActualWidth < 750) || small != (ActualWidth < 570);
        Resize(); if (changed) Rebuild();
    }
    void Resize()
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        compact = w < 750; small = w < 570;
        Hero.Height = ActualHeight is > 0 and < 600 ? 182 : 226;
        Status.FontSize = Hero.Height < 200 ? 30 : small ? 36 : 40;
        Target.MaxWidth = Math.Max(126, w * .55 - 100);
        Fabric.Opacity = small ? .33 : compact ? .67 : 1;
        Intro.Margin = new Thickness(small ? 18 : 28, Hero.Height < 200 ? 41 : 53, 16, 0);
        EmptyAction.Visibility = ActualHeight is > 0 and < 565 ? Visibility.Collapsed : Visibility.Visible;
        EmptyIcon.Visibility = ActualHeight is > 0 and < 600 ? Visibility.Collapsed : Visibility.Visible;
        Tools.Margin = new Thickness(small ? 14 : 24, 12, small ? 14 : 24, 14);
        SearchKey.Visibility = !small && Query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Counter.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        Add.Content = small ? Symbol("plus") : Caption("plus", L("Добавить"), Ink, true);
        Add.Padding = new Thickness(small ? 11 : 16, 0, small ? 11 : 16, 0);
        Footer();
    }
    void Footer()
    {
        void TaskButton(Button b, string glyph, string title, bool running, string shortcut)
        {
            var name = L(running ? "Отменить" : title);
            var brush = running ? Ice : Quiet;
            b.Content = compact ? Symbol(running ? "stop" : glyph, 18, brush)
                : Caption(running ? "stop" : glyph, name, brush);
            DescribeTask(b, b == Test
                ? running ? "Отменить проверку пинга" : preview ? "Показать пример проверки пинга" : "Проверить пинг"
                : running ? "Отменить обновление" : "Обновить подписки", shortcut);
        }
        TaskButton(Reload, "refresh", "Обновить", refreshing != null, "Ctrl+R");
        TaskButton(Test, "ping", "Пинг", testing != null, "Ctrl+T");
        Reload.IsEnabled = refreshing != null || lib.Sources.Any(s => s.Url != null) || preview;
        Test.IsEnabled = testing != null || lib.All.Any();
        UpdateCount();
    }
    void SystemPreferencesChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) SyncMotion();
        if (lib.General.Theme == ClientTheme.System && PreferencesWindow == null &&
            Appearance.Resolve(ClientTheme.System) != Appearance.Active) RestoreAppearance();
    }

    void SyncMotion()
    {
        var show = IsVisible && WindowState != WindowState.Minimized;
        bool enabled = show && SystemParameters.ClientAreaAnimation && !lib.ReduceMotion;
        Motion.SetEnabled(this, enabled);
        UpdateWave();
        if (!enabled)
        {
            Slide.BeginAnimation(TranslateTransform.XProperty, null);
            ThumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        }
    }

    void UpdateHeader(bool animate = false)
    {
        var current = active ?? TargetServer;
        var oldStatus = Status.Text;
        var oldTarget = Target.Text;
        Status.Text = L(stopping ? "Отключение" : connecting != null ? (active == null ? "Подключение" : "Переключение") :
            active != null ? "Подключено" : "Отключено");
        Target.Text = current == null ? L("Сервер не выбран") : ServerTitle(current);
        if (Motion.GetEnabled(this))
        {
            if (oldStatus != Status.Text) Motion.Reveal(Status, 6, .48, 210);
            if (oldTarget != Target.Text) Motion.Reveal(Endpoint, 4, .45);
        }
        Target.ToolTip = current == null ? null : Target.Text;
        HeroFlag.Content = current == null ? null : CountryFlag.Create(EffectiveCountry(current), 21);
        HeroFlag.Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
        bool showRus = lib.Routing.RusDirect;
        bool revealRus = showRus && RusIndicator.Visibility != Visibility.Visible;
        RusIndicator.Visibility = showRus ? Visibility.Visible : Visibility.Collapsed;
        if (showRus) Hint(RusIndicator, "RUS · " + L("Экспериментально") + ". " + L(RusRouting.Hint));
        if (revealRus && Motion.GetEnabled(this)) Motion.Reveal(RusIndicator, 3, .5, 160);
        SyncTimer();
        var button = L(connecting != null ? "Отменить" : active != null ? "Отключить" : "Подключить");
        Connect.Content = Caption(connecting != null ? "close" : "power", button, Paint("#111215"), true, 15);
        AutomationProperties.SetName(Connect, button);
        Connect.IsEnabled = !recovering && !stopping && (current != null || connecting != null);
        ModeBox.IsEnabled = !Busy;
        Motion.Tint(Proxy, ForegroundProperty, (SolidColorBrush)(lib.Tun ? Quiet : Ink));
        Motion.Tint(Tun, ForegroundProperty, lib.Tun ? Lavender : (SolidColorBrush)Quiet);
        UpdateThumb(animate);
        PaintConnection(Status.Text != oldStatus);
        UpdateWave();
        Route.Content = Symbol("link", 18, lib.Entry == null ? Quiet : Ice);
        Hint(Route, lib.Find(lib.Entry) is { } entry ? F("Вход через {0}", ServerTitle(entry)) : L("Цепочка серверов"));
        if (tray != null) tray.Text = $"{App.DisplayName} · {Status.Text}";
    }
    void SyncTimer()
    {
        timer.IsEnabled = active != null && !exiting && IsVisible && WindowState != WindowState.Minimized;
        UpdateTime();
    }
    void UpdateTime()
    {
        Detail.Foreground = active != null ? Green : Quiet;
        Detail.Text = active != null ? (DateTime.UtcNow - connectedAt).ToString(@"hh\:mm\:ss") :
            lib.Find(lib.Entry) is { } e ? F("через {0}", ServerTitle(e)) : TargetServer?.Protocol.ToUpperInvariant() ?? "";
        Detail.MaxWidth = small ? 100 : 195; Detail.TextTrimming = TextTrimming.CharacterEllipsis;
    }
    void SelectProxy(object sender, RoutedEventArgs args) => SetMode(false);
    void SelectTun(object sender, RoutedEventArgs args) => SetMode(true);
    void SetMode(bool tun)
    {
        if (Busy || lib.Tun == tun) return;
        if (active != null && VpnEngine.ValidationError(active, tun, lib.Find(lib.Entry)) is { } error)
        {
            if (error == TunnelManager.SetupHint) OpenSettings(1);
            else Alert(error);
            return;
        }
        lib.Tun = tun; Save(); UpdateHeader(true); Fabric.React(WaveAction.Mode);
        if (active != null) _ = Start(lib.Find(active.Id) ?? active);
    }
    void SelectServer(Server server)
    {
        if (Busy) return;
        if (server.Id == lib.Entry) { Alert("Выберите разные серверы для входа и выхода"); return; }
        if (active != null && active.Id != server.Id) { _ = Start(server); return; }
        bool resetMarks = marked.Count > 0;
        if (lib.Selected == server.Id && !resetMarks) return;
        marked.Clear();
        if (lib.Selected != server.Id) Fabric.React(WaveAction.Select);
        lib.Selected = server.Id;
        if (resetMarks) Render(true);
        else { Save(); RefreshSelection(); }
    }
    async void Toggle(object sender, RoutedEventArgs args)
    {
        if (recovering || stopping) return;
        if (connecting != null) { connecting.Cancel(); return; }
        if (active != null) { await Stop(); return; }
        if (!preview && TargetServer != null && lib.Tun && !TunnelManager.Elevated &&
            TunnelManager.State != TunnelState.Running) { OpenSettings(1); return; }
        if (TargetServer is { } target) await Start(target);
        else OpenImport(this, new());
    }
    async Task Start(Server server)
    {
        if (Busy || exiting) return;
        if (marked.Count > 0) { marked.Clear(); Rebuild(); }
        if (preview) { Alert("Режим просмотра. Для подключения откройте Veil Lite без --preview и добавьте свой сервер.", false); return; }
        if (VpnEngine.ValidationError(server, lib.Tun, lib.Find(lib.Entry)) is { } error)
        { Alert(error); return; }
        Notice.Visibility = Visibility.Collapsed;
        lib.Selected = server.Id;
        using var cts = new CancellationTokenSource();
        connecting = cts; Render(true);
        try
        {
            engine.Configure(lib);
            await engine.ConnectAsync(lib.All.ToList(), server, lib.Tun, cts.Token);
            if (cts.IsCancellationRequested) { await engine.DisconnectAsync(); active = null; return; }
            if (active == null) { connectedAt = DateTime.UtcNow; NotifyConnection(true); }
            active = server; Record(lib.Tun ? "Туннель запущен" : "Системный прокси включён");
        }
        catch (OperationCanceledException) { active = null; Record("Подключение отменено"); }
        catch (Exception ex) { active = null; Alert(Safe(ex)); }
        finally
        {
            connecting = null;
            Render();
            if (cts.IsCancellationRequested) Fabric.React(WaveAction.Cancel);
        }
    }
    async Task Stop()
    {
        stopping = true; connecting?.Cancel(); UpdateHeader();
        try { await engine.DisconnectAsync(); NotifyConnection(false); Record("Отключено"); }
        catch (Exception ex) { Alert(Safe(ex)); }
        finally { active = null; stopping = false; Render(); }
    }
    bool quit;
    async void ClosingApp(object? sender, CancelEventArgs e)
    {
        PreferencesWindow?.Close();
        if (allowClose || preview)
        {
            testing?.Cancel();
            refreshing?.Cancel();
            return;
        }
        e.Cancel = true;
        if (!quit && lib.Tray && lib.General.ShowTray) { Hide(); return; }
        if (exiting) return;
        exiting = true; IsEnabled = false;
        SyncReleases();
        links?.Cancel();
        testing?.Cancel(); refreshing?.Cancel(); timer.Stop();
        Save();
        await Dispatcher.Yield();
        await Stop();
        tray?.ContextMenuStrip?.Dispose(); tray?.Dispose(); icon?.Dispose();
        allowClose = true;
        Close();
    }
}
