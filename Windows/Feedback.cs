// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using static Veil.Windows.Strings;
using static Veil.Windows.Ui;

namespace Veil.Windows;

public partial class MainWindow
{
    static readonly SolidColorBrush IdleButton = (SolidColorBrush)Paint("#F3F5F8"),
        LiveButton = (SolidColorBrush)Paint("#B9F2DC"), BusyButton = (SolidColorBrush)Paint("#CBE9FF"),
        ProxyThumb = (SolidColorBrush)Paint("#393B41"), TunnelThumb = (SolidColorBrush)Paint("#383856");

    WaveScene CurrentScene =>
        stopping ? WaveScene.Stopping :
        connecting != null ? active == null ? WaveScene.Starting : WaveScene.Switching :
        testing != null ? WaveScene.Testing :
        refreshing != null ? WaveScene.Refreshing :
        active != null ? lib.Tun ? WaveScene.ConnectedTun : WaveScene.Connected :
        lib.Tun ? WaveScene.Tunnel : WaveScene.Idle;

    void UpdateWave() => Fabric.Update(CurrentScene, Motion.GetEnabled(this),
        !preview && !stopping && (connecting != null || active != null));

    void BindFeedback()
    {
        Query.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            bool focused = Query.IsKeyboardFocusWithin;
            var glass = Symbol("search", 19, focused ? Ice : Quiet);
            Magnifier.Content = glass;
            if (focused && Motion.GetEnabled(this))
            {
                Motion.Grow(glass);
                Fabric.React(WaveAction.Search);
            }
        };
        foreach (var b in new[] { Settings, Add, Route, Filters, Test, Reload, Logs, ClearQuery })
        {
            b.MouseEnter += (_, _) =>
            {
                if (!Motion.GetEnabled(b) || !b.IsEnabled) return;
                var icon = b.Content is StackPanel p && p.Children.Count > 0 ? p.Children[0] : b.Content as UIElement;
                if (icon == null) return;
                if (b == Settings || b == Reload || b == ClearQuery) Motion.Turn(icon, b == Settings ? -42 : -22);
                else Motion.Grow(icon, .84);
            };
        }
    }

    void PaintConnection(bool changed)
    {
        bool changing = connecting != null || stopping;
        Motion.Tint(Connect, BackgroundProperty, changing ? BusyButton : active != null ? LiveButton : IdleButton);
        Motion.Tint(Thumb, Border.BackgroundProperty, Appearance.Light ? IdleButton : lib.Tun ? TunnelThumb : ProxyThumb);
        Motion.Tint(Brand, Shape.FillProperty, changing ? (SolidColorBrush)Ice :
            active != null ? Mint : lib.Tun ? Lavender : (SolidColorBrush)Ink);
        if (!changed || !Motion.GetEnabled(this)) return;
        if (Connect.Content is StackPanel panel) Motion.Reveal(panel, 3, .50, 155);
    }

    void UpdateThumb(bool animate)
    {
        var offset = lib.Tun ? 80 : 0;
        var width = lib.Tun ? 66d / 80 : 1;
        if (!animate && (Slide.HasAnimatedProperties || Slide.X == offset)) return;
        var x = Slide.X;
        var scale = ThumbScale.ScaleX;
        Slide.X = offset;
        ThumbScale.ScaleX = width;
        var move = animate && Motion.GetEnabled(this);
        Slide.BeginAnimation(TranslateTransform.XProperty, move ? Motion.Tween(x, offset, 170) : null);
        ThumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, move ? Motion.Tween(scale, width, 170) : null);
    }

    void DescribeTask(Button button, string name, string hotkey)
    {
        name = L(name);
        button.ToolTip = $"{name} ({hotkey})";
        AutomationProperties.SetName(button, name);
    }

    void ShowProgress(int done, int total)
    {
        var previous = (double)TaskFill.GetAnimationBaseValue(ScaleTransform.ScaleXProperty);
        bool animate = Motion.GetEnabled(this);
        // Let the last measurement reach the far edge. A cancelled run just clears.
        if (total == 0 && previous == 1 && animate)
        {
            if (TaskTrack.HasAnimatedProperties) return;
            var fade = Motion.Tween(1, 0, 130);
            fade.BeginTime = TimeSpan.FromMilliseconds(155);
            fade.Completed += (_, _) =>
            {
                if (testing != null || refreshing != null) return;
                TaskTrack.BeginAnimation(OpacityProperty, null);
                TaskTrack.Visibility = Visibility.Collapsed;
                TaskFill.ScaleX = 0;
            };
            TaskTrack.BeginAnimation(OpacityProperty, fade);
            return;
        }
        if (TaskTrack.HasAnimatedProperties) TaskTrack.BeginAnimation(OpacityProperty, null);
        TaskTrack.Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
        var target = total == 0 ? 0 : (double)done / total;
        if (target == previous) return;
        double from = TaskFill.ScaleX;
        TaskFill.ScaleX = target;
        TaskFill.BeginAnimation(ScaleTransform.ScaleXProperty,
            target > 0 && animate ? Motion.Tween(from, target, 155) : null);
    }

    void UpdateCount()
    {
        int total = testing != null ? testCount : refreshing != null ? refreshCount : 0;
        int done = testing != null ? testCount - pendingPings.Count : refreshedCount;
        ShowProgress(done, total);
        Counter.Text = total > 0
            ? $"{L(testing != null ? preview ? "Пример пинга" : "Проверено" : "Подписки")}: {F("{0} из {1}", done, total)}"
            : $"{L("Серверов")}: {serverCount}";
        Counter.Foreground = testing != null || refreshing != null ? Ice : Dim;
        Counter.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
    }

    int testCount, serverCount, refreshedCount, refreshCount;
    readonly HashSet<string> pendingPings = [];
    readonly HashSet<ContentControl> readings = [];

    internal static Brush ExpiryTone(TimeSpan remaining) =>
        remaining <= TimeSpan.FromDays(1) ? Coral : remaining <= TimeSpan.FromDays(7) ? Amber : Quiet;

    FrameworkElement SubscriptionExpiry(Source source)
    {
        var left = source.Expiry - DateTimeOffset.UtcNow;
        string? until = source.Expiry?.ToLocalTime().ToString(Strings.Current is "ja" or "zh" ? "M月d日" : "d MMM", Strings.UiCulture).TrimEnd('.');
        var expiry = left <= TimeSpan.Zero ? L("Истекла") : until == null ? null : F("до {0}", until);
        var expiryInk = left.HasValue ? ExpiryTone(left.Value) : Quiet;
        return Label(expiry ?? "", 13, expiryInk);
    }

    // Keep virtualized rows and their focus in place as results arrive.
    ContentControl Reading(Server s)
    {
        var slot = new ContentControl
        {
            Tag = s.Id,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false
        };
        slot.Loaded += (_, _) => { readings.Add(slot); SetReading(slot, false); };
        slot.Unloaded += (_, _) => readings.Remove(slot);
        return slot;
    }

    void SetReading(ContentControl slot, bool fresh)
    {
        var id = (string)slot.Tag;
        bool measured = pings.TryGetValue(id, out var value);
        bool pending = pendingPings.Contains(id);
        slot.Content = LatencyIndicator.Create(measured, value.Milliseconds, pending, small, Motion.GetEnabled(this), fresh,
            measured ? value.Mode : lib.PingMode);
    }

    void StartMeasurements(IEnumerable<Server> servers)
    {
        pendingPings.UnionWith(servers.Select(s => s.Id));
        testCount = pendingPings.Count;
        foreach (var slot in readings)
            if (pendingPings.Contains((string)slot.Tag)) SetReading(slot, false);
        Footer();
        UpdateWave();
    }

    void ClearMeasurements()
    {
        pings.Clear();
        pendingPings.Clear();
        testCount = 0;
        foreach (var slot in readings) SetReading(slot, false);
    }

    void ForgetMeasurement(string id)
    {
        pings.Remove(id);
        if (pendingPings.Remove(id)) testCount--;
    }

    bool countQueued;
    void Measurement(string id, LatencySample value)
    {
        pings[id] = value;
        pendingPings.Remove(id);
        foreach (var slot in readings)
            if ((string)slot.Tag == id) SetReading(slot, true);
        if (countQueued) return;
        countQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            countQueued = false;
            if (testing != null) UpdateCount();
        }, System.Windows.Threading.DispatcherPriority.Render);
    }

    void EndMeasurements()
    {
        if (pendingPings.Count == 0 && testing?.IsCancellationRequested == false) UpdateCount();
        testing = null;
        if (pendingPings.Count > 0)
        {
            var unfinished = pendingPings.ToHashSet();
            pendingPings.Clear();
            foreach (var slot in readings)
                if (unfinished.Contains((string)slot.Tag)) SetReading(slot, false);
        }
        if (lib.Order == OrderBy.Ping) Rebuild();
        else Footer();
        UpdateWave();
    }
}
