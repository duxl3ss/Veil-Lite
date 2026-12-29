using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Veil.Windows.Tests;

internal static class SourceActionTests
{
    internal static void Run()
    {
        var profiles = Library.Preview();
        profiles.General.Language = "ru";
        profiles.ReduceMotion = true;
        var servers = profiles.All.ToArray();
        var first = new Source("first", "Alpha", [.. servers.Take(4)]) { Url = "https://one.invalid/secret" };
        var second = new Source("second", "Beta", [servers[4] with { Protocol = "VLESS" }, servers[5]]) { Url = "https://two.invalid/secret" };
        profiles.Sources.Clear();
        profiles.Sources.AddRange([first, second]);
        profiles.Collapsed.Add(second.Id);
        var edited = first with { Name = "Renamed", Pinned = true };
        var merged = ProfileImport.MergePreferences(first, edited, first with { Servers = [servers[0]] });
        Check(merged.Pinned && merged.Name == edited.Name && merged.Servers.Count == 1, "Retain edits during refresh");
        CheckInFlightRefresh(first, second);

        var window = new MainWindow(profiles, preview: true)
        {
            ShowInTaskbar = false, ShowActivated = false, Width = 936, Height = 758,
            WindowStartupLocation = WindowStartupLocation.Manual, Top = -20000, Left = -20000
        };
        try
        {
            window.Show();
            window.Query.Text = "VLESS";
            Layout();
            Click(ButtonNamed("Проверить пинг · Alpha"));
            Check(window.Counter.Text.EndsWith("из 4") && !ButtonNamed("Проверить пинг · Beta").IsEnabled,
                "Check the full subscription even through a search, excluding other subscriptions");
            Check(AutomationProperties.GetName(window.Test) == "Отменить проверку пинга", "Global cancel available");

            window.Query.Clear();
            Layout();
            Click(ButtonNamed("Отменить проверку пинга · Alpha"));
            WaitUntilIdle();
            Click(ButtonNamed("Проверить пинг · Beta"));
            Check(window.Counter.Text.EndsWith("из 2") && profiles.Collapsed.Contains(second.Id),
                "Test a collapsed subscription without expanding it");
            WaitUntilIdle();
            Check(ButtonNamed("Проверить пинг · Alpha").IsEnabled && profiles.Selected == "NL",
                "Scoped ping restores controls without changing the selection");

            Click(window.Test);
            Check(!ButtonNamed("Проверить пинг · Alpha").IsEnabled && !ButtonNamed("Проверить пинг · Beta").IsEnabled,
                "Subscription buttons cannot cancel a global run");
            Click(window.Test);
            WaitUntilIdle();
            Click(ButtonNamed("Обновить подписку · Beta"));
            Check(window.Message.Text == "Демонстрационная подписка не обновляется" &&
                  profiles.Sources.SequenceEqual([first, second]), "Preview refresh stays offline and preserves both lists");
        }
        finally { window.Close(); }

        void Layout()
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }
        Button ButtonNamed(string name) => Buttons(window.Rows).Single(b => AutomationProperties.GetName(b) == name);
        static void Click(Button button)
        {
            Check(button.IsVisible && button.IsEnabled, AutomationProperties.GetName(button));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        void WaitUntilIdle()
        {
            var deadline = Environment.TickCount64 + 3000;
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) =>
            {
                if (!window.TaskTrack.IsVisible || Environment.TickCount64 >= deadline) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Layout();
            Check(!window.TaskTrack.IsVisible, "Finish or cancel subscription task");
        }
    }

    static void CheckInFlightRefresh(Source first, Source second)
    {
        var request = first with { Servers = [.. first.Servers] };
        var local = first with { Servers = [.. first.Servers] };
        var old = request.Servers[0];
        local.Servers[0] = old with { Alias = "Home", Tags = ["media"], Hidden = true, Pinned = true };
        var moved = old with { Profile = "trojan://demo@new.invalid:443", Name = "Updated" };
        var added = moved with { Id = "added", Name = "New" };
        var updated = first with { Servers = [added, first.Servers[1], moved] };
        var merged = ProfileImport.MergePreferences(request, local, updated);
        Check(merged.Servers is [var newServer, var unchanged, var retained] &&
              newServer == added && unchanged == first.Servers[1] && retained.Profile == moved.Profile &&
              retained is { Name: "Updated", Alias: "Home", Tags: ["media"], Pinned: true, Hidden: true },
              "Preserve provider order, new profile and simultaneous local edits");
        Check(request.Servers[0] == old && updated.Servers[2] == moved, "Do not mutate either snapshot");
        var library = new Library { Sources = [merged, second] };
        var targets = MainWindow.CurrentPingTargets(library, [old, first.Servers[3], second.Servers[0], old]);
        Check(targets.SequenceEqual([merged.Servers[2], second.Servers[0]]),
              "Resolve menu order against refreshed profiles and skip deleted or duplicate targets");
    }

    static IEnumerable<Button> Buttons(DependencyObject node)
    {
        if (node is Button button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); ++i)
            foreach (var child in Buttons(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Subscription action failed: {scenario}");
    }
}
