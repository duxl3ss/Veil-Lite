using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal static class Preferences
{
    // Keep profile secrets out of extra JSON copies. Only metadata is changed in this window.
    internal static Library Edit(Library current)
    {
        var copy = new Library { Sources = [.. current.Sources], Selected = current.Selected };
        Copy(current, copy);
        copy.General = Clone(current.General);
        copy.Tunnel = current.Tunnel with { };
        copy.Routing = Clone(current.Routing);
        return copy;
    }
    static T Clone<T>(T value)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(value);
        try { return JsonSerializer.Deserialize<T>(data)!; }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    internal static void Copy(Library source, Library destination)
    {
        destination.General = source.General;
        destination.Tunnel = source.Tunnel;
        destination.Tun = source.Tun;
        destination.Mtu = source.Mtu;
        destination.Ipv4Only = source.Ipv4Only;
        destination.Entry = source.Entry;
        destination.Routing = source.Routing;
        destination.PingMode = source.PingMode;
        destination.Tray = source.Tray;
        destination.ConnectOnStart = source.ConnectOnStart;
        destination.ReduceMotion = source.ReduceMotion;
    }

    internal static bool NetworkChanged(Library a, Library b) =>
        a.Tun != b.Tun || a.Entry != b.Entry || a.Tunnel != b.Tunnel || a.Mtu != b.Mtu ||
        a.Ipv4Only != b.Ipv4Only ||
        JsonSerializer.Serialize(a.Routing) != JsonSerializer.Serialize(b.Routing) ||
        a.Routing.Groups.Any(g => g.Automatic && a.Routing.Rules.Any(r => r.Enabled && r.Target == "grp-" + g.Id)
            && !g.Resolve(a).Select(s => s.Id).SequenceEqual(g.Resolve(b).Select(s => s.Id)));

    const string KeyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string CommandLine => "\"" + Environment.ProcessPath + "\"";
    internal static bool AtLogin()
    {
        using var key = Registry.CurrentUser.OpenSubKey(KeyName);
        return string.Equals(key?.GetValue("VeilLite") as string, CommandLine, StringComparison.OrdinalIgnoreCase);
    }
    internal static void SetLogin(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyName);
        if (enabled) key.SetValue("VeilLite", CommandLine);
        else if (AtLogin()) key.DeleteValue("VeilLite", false);
    }
}

internal sealed partial class SettingsWindow
{
    bool committed;
    bool reset;
    readonly bool initialMode;
    readonly string? initialEntry;
    readonly HashSet<string> originalGroups;
    internal Library Draft => draft;
    // Tray actions and in-flight work may still update the live library.
    internal void MergeLiveState(Library latest)
    {
        draft.Selected = latest.Selected;
        if (reset) return;
        if (draft.Entry == initialEntry) draft.Entry = latest.Entry;
        if (draft.Tun == initialMode) draft.Tun = latest.Tun;
        foreach (var group in latest.Routing.Groups.Where(g => !originalGroups.Contains(g.Id)))
            if (draft.Routing.Groups.All(g => g.Id != group.Id)) draft.Routing.Groups.Add(group);
    }

    void AddReset()
    {
        var section = Section("Сброс");
        var resetButton = Command(section, "Сбросить настройки", "Серверы и подписки сохранятся", "Сбросить…", () =>
        {
            if (MessageBox.Show(host, L("Вернуть настройки по умолчанию? Серверы и подписки сохранятся."),
                App.DisplayName, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel, DialogDirection) != MessageBoxResult.OK) return;
            reset = true;
            RegisterLinks = null;
            var clean = new Library { Selected = draft.Selected, Sources = [.. draft.Sources] };
            draft = clean;
            editingGroup = editingRule = null;
            editingResolver = null;
            SyncAnimation();
            PreviewAppearance();
            ShowPage(0);
            Notice.Text = L("Нажмите «Сохранить», чтобы применить сброс");
            Notice.Foreground = Amber;
        });
        resetButton.Foreground = Coral;
    }

    internal void Commit()
    {
        if (committed || closed) return;
        host.MergeInto(this);
        if (ValidateTunnel() is { } tunnel) { ShowPage(1); Error(tunnel); return; }
        if (ValidateRouting() is { } routes)
        {
            if (CurrentPage < 4) ShowPage(routes.Contains("DNS") ? 6 : 4);
            Error(routes); return;
        }
        if (host.ApplySettings(this, reset) is { } message) { Error(message); return; }
        committed = true;
        Close();
    }
}

public partial class MainWindow
{
    internal bool IsPreview => preview;
    internal bool IsConnected => active != null;
    internal SettingsWindow? PreferencesWindow { get; private set; }
    readonly double[] settingsOffsets = new double[SettingsWindow.PageCount];
    double savedServerOffset;
    int lastSettingsPage;

    void ShowSettings(object sender, RoutedEventArgs args) => OpenSettings(PreferencesWindow?.CurrentPage ?? lastSettingsPage);
    internal void MergeInto(SettingsWindow dialog) => dialog.MergeLiveState(lib);

    internal void OpenSettings(int pane)
    {
        if (PreferencesWindow is { } existing)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (existing.CurrentPage != pane) existing.ShowPage(pane);
            return;
        }
        var copy = Preferences.Edit(lib);
        if (!preview)
        {
            try { copy.General.LaunchAtLogin = Preferences.AtLogin(); }
            catch { Alert("Не удалось проверить автозапуск Veil Lite"); }
        }
        savedServerOffset = ServerScroller(Rows)?.VerticalOffset ?? 0;
        PreferencesWindow = new SettingsWindow(this, copy, pane, settingsOffsets);
        MainContent.Visibility = Visibility.Hidden;
        PreferencesHost.Content = PreferencesWindow;
        PreferencesHost.Visibility = Visibility.Visible;
        PreferencesHost.UpdateLayout();
    }

    internal void DismissSettings(SettingsWindow settings)
    {
        if (PreferencesWindow != settings) return;
        lastSettingsPage = settings.CurrentPage;
        PreferencesWindow = null;
        PreferencesHost.Visibility = Visibility.Collapsed;
        PreferencesHost.Content = null;
        MainContent.Visibility = Visibility.Visible;
        if (IsVisible) Settings.Focus();
        // Applying a theme or language can replace the virtualized ItemsSource.
        ServerScroller(Rows)?.ScrollToVerticalOffset(savedServerOffset);
    }

    static ScrollViewer? ServerScroller(DependencyObject node)
    {
        if (node is ScrollViewer scroll) return scroll;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (ServerScroller(VisualTreeHelper.GetChild(node, i)) is { } child) return child;
        return null;
    }

    internal string? ApplySettings(SettingsWindow dialog, bool reset)
    {
        if (Busy || exiting) return "Дождитесь окончания переключения";
        var edited = dialog.Draft;
        if (edited.Entry != null && (edited.Entry == lib.Selected || lib.Find(edited.Entry) is not { Hidden: false }))
            return "Проверьте выбранный входной сервер";
        var next = new Library
        {
            Sources = [.. lib.Sources],
            Selected = lib.Selected,
            LastReleaseCheck = lib.LastReleaseCheck,
            Collapsed = reset ? [] : lib.Collapsed,
            Group = reset ? GroupBy.Source : lib.Group,
            Order = reset ? OrderBy.Manual : lib.Order,
        };
        Preferences.Copy(edited, next);
        bool reconnect = active != null && Preferences.NetworkChanged(lib, next);
        if (reconnect && VpnEngine.ValidationError(active!, next.Tun, next.Find(next.Entry)) is { } problem) return problem;
        if (RoutingConfig.Validate(next) is { } routeError) return routeError;
        bool changedLogin = false;
        bool changedLinks = false;
        if (!preview)
        {
            if (dialog.RegisterLinks is bool enabled)
            {
                try
                {
                    changedLinks = enabled != (SubscriptionLinks.Registration == LinkRegistration.Ours);
                    if (changedLinks) SubscriptionLinks.Register(enabled);
                }
                catch { return SubscriptionLinks.Error; }
            }
            try
            {
                if (Preferences.AtLogin() != next.General.LaunchAtLogin)
                {
                    Preferences.SetLogin(next.General.LaunchAtLogin);
                    changedLogin = true;
                }
                vault.Save(next);
            }
            catch
            {
                if (changedLinks) try { SubscriptionLinks.Register(dialog.RegisterLinks != true); }
                    catch { return SubscriptionLinks.Error; }
                if (changedLogin) try { Preferences.SetLogin(!next.General.LaunchAtLogin); }
                    catch { return "Проверьте параметры автозапуска Windows. Не удалось сохранить настройки"; }
                return "Не удалось сохранить настройки. Проверьте доступ к папке Veil Lite и автозапуску";
            }
        }
        if (lib.PingMode != next.PingMode || lib.Entry != next.Entry || lib.Tunnel != next.Tunnel)
        {
            testing?.Cancel();
            if (!preview) ClearMeasurements();
        }
        Preferences.Copy(next, lib);
        lib.Group = next.Group; lib.Order = next.Order;
        if (reset) lib.Collapsed.Clear();
        lib.Sources.Clear();
        lib.Sources.AddRange(next.Sources);
        engine.Configure(lib);
        if (!preview)
        {
            ShowInTaskbar = !lib.General.HideTaskbar;
            if (tray != null) tray.Visible = lib.General.ShowTray;
            if (changedLinks) SyncLinks();
            SyncReleases();
        }
        RestoreAppearance();
        Fabric.React(WaveAction.Save);
        if (reconnect && active is { } live) _ = Start(lib.Find(live.Id) ?? live);
        return null;
    }

    internal void RestoreAppearance()
    {
        Appearance.Apply(lib.General);
        SyncMotion();
        RefreshChrome();
    }

    internal void RefreshChrome()
    {
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiCulture.IetfLanguageTag);
        FlowDirection = Appearance.Direction;
        Placeholder.Text = L("Поиск серверов");
        Proxy.Content = L("Прокси");
        Magnifier.Content = Symbol("search", 19, Query.IsKeyboardFocusWithin ? Ice : Quiet);
        Settings.Content = Symbol("settings", 19, Quiet);
        Logs.Content = Symbol("logs", 20, Quiet);
        EmptyIcon.Content = Symbol("server", 32, Dim);
        Dismiss.Content = Symbol("close", 16, Quiet);
        ClearQuery.Content = Symbol("close", 16, Quiet);
        Hint(Settings, L("Настройки") + " (Ctrl+,)");
        Hint(Logs, L("Журнал"));
        Hint(Filters, L("Фильтры и сортировка"));
        if (ChromeButtons.Children.Count == 3)
        {
            ((Button)ChromeButtons.Children[0]).Content = Symbol("min", 14, Ink);
            ((Button)ChromeButtons.Children[1]).Content = Symbol(WindowState == WindowState.Maximized ? "restore" : "max", 14, Ink);
            ((Button)ChromeButtons.Children[2]).Content = Symbol("close", 14, Ink);
        }
        LocalizeChrome();
        if (offeredTag != null) OfferRelease(offeredTag);
        Resize();
        Render();
    }

    void NotifyConnection(bool connected)
    {
        if (preview || exiting || tray == null || !lib.General.Notify || !tray.Visible) return;
        tray.ShowBalloonTip(3000, App.DisplayName, L(connected ? "Подключено" : "Отключено"), System.Windows.Forms.ToolTipIcon.Info);
    }
}
