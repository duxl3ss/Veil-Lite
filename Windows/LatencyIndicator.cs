// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal sealed class LatencyIndicator : StackPanel
{
    static readonly Brush Off = Paint("#454951");
    readonly StackPanel bars = Row();
    readonly bool pending, animate;
    readonly int level;
    bool fresh, running;

    internal static FrameworkElement Create(bool measured, int? milliseconds, bool pending, bool compact, bool animate, bool fresh, PingMode mode = PingMode.Tcp)
        => new LatencyIndicator(measured, milliseconds, pending, compact, animate, fresh, mode);

    LatencyIndicator(bool measured, int? milliseconds, bool pending, bool compact, bool animate, bool fresh, PingMode mode)
    {
        this.pending = pending;
        var (moderate, slow) = TunnelPreferences.Thresholds(mode);
        var (color, count, text, hint) = (pending, measured, milliseconds) switch
        {
            (true, _, _) => (Ice, 4, "…", L("Измеряется задержка")),
            (_, false, _) => (Dim, 0, "—", L("Задержка ещё не измерялась")),
            (_, _, null) => (Dim, 0, L("н/д"), L("Сервер не ответил на проверку задержки")),
            (_, _, int ms) when ms < moderate => (Mint, 4, F("{0} мс", milliseconds), F("Низкая задержка, {0} мс", milliseconds)),
            (_, _, int ms) when ms < slow => (Amber, 3, F("{0} мс", milliseconds), F("Средняя задержка, {0} мс", milliseconds)),
            _ => (Coral, 1, F("{0} мс", milliseconds), F("Высокая задержка, {0} мс", milliseconds))
        };
        level = count;
        if (measured && !pending) hint = (mode == PingMode.Icmp ? "ICMP" : "TCP") + " · " + hint;
        this.animate = animate && (pending || fresh && level > 0);
        this.fresh = fresh && !pending;
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Center;
        Hint(this, hint);

        for (int i = 0; i < 4; i++)
        {
            bars.Children.Add(new Border
            {
                Width = compact ? 2 : 3,
                Height = 4 + 3 * i,
                CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = i < level ? color : Off,
                RenderTransformOrigin = new Point(.5, 1)
            }.Space(i == 0 ? 0 : 2));
        }
        Children.Add(bars.Space(0, 0, compact ? 4 : 7));
        var value = Label(text, 13, color);
        value.SetResourceReference(TextBlock.FontFamilyProperty, "BodyTypeface");
        value.TextAlignment = TextAlignment.Right;
        value.MinWidth = compact ? 41 : 46;
        value.MaxWidth = compact ? 56 : 68;
        Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
        AutomationProperties.SetName(value, hint);
        Children.Add(value);

        if (!this.animate) return;
        Loaded += (_, _) => Sync();
        Unloaded += (_, _) => Stop();
        IsVisibleChanged += (_, _) => Sync();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (animate && e.Property == Motion.EnabledProperty) Sync();
    }

    void Sync()
    {
        if (!IsLoaded || !IsVisible || !Motion.GetEnabled(this)) { Stop(); return; }
        if (running || !(pending || fresh)) return;
        running = true;
        fresh = false;
        for (int i = 0; i < level; i++)
        {
            var bar = (Border)bars.Children[i];
            if (pending)
            {
                var pulse = Motion.Tween(.28, 1, 360);
                pulse.BeginTime = TimeSpan.FromMilliseconds(i * 100);
                pulse.AutoReverse = true;
                pulse.RepeatBehavior = RepeatBehavior.Forever;
                bar.Opacity = .28;
                bar.BeginAnimation(OpacityProperty, pulse);
            }
            else
            {
                // BeginTime leaves the base value visible until this bar's turn.
                var scale = new ScaleTransform(1, 0);
                bar.RenderTransform = scale;
                var rise = Motion.Tween(0, 1, 165);
                rise.BeginTime = TimeSpan.FromMilliseconds(i * 32);
                rise.Completed += (_, _) => scale.ScaleY = 1;
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, rise);
            }
        }
    }

    void Stop()
    {
        if (!running) return;
        running = false;
        foreach (Border bar in bars.Children)
        {
            bar.BeginAnimation(OpacityProperty, null);
            bar.Opacity = 1;
            if (bar.RenderTransform is ScaleTransform scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                bar.RenderTransform = Transform.Identity;
            }
        }
    }
}
