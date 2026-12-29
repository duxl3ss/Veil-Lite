using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Veil.Windows.Tests;

internal static class ListLayoutTests
{
    internal static void Run()
    {
        var servers = new List<Server>
        {
            new("auto", "⚡ ☆ Авто | Самый быстрый", "EU", "VLESS", ""),
            new("nl", "🎮 ⚡ ☆ LTE Авто - Нидерланды", "NL", "VLESS", ""),
            new("se", "🎮 ⚡ ☆ LTE Авто - Швеция", "SE", "VLESS", ""),
            new("de", "🎮 ⚡ ☆ LTE Авто - Германия", "DE", "VLESS", ""),
            new("de2", "🎮 ⚡ ☆ LTE Авто - Германия #2", "DE", "VLESS", ""),
            new("lv", "🧑🏽‍💻 LTE Авто - Латвия", "LV", "Hysteria2", "")
        };
        for (int i = servers.Count + 1; i <= 669; i++)
            servers.Add(new($"server-{i}", $"🏳️‍🌈 🇪🇪 Эстония #{i}", "", "VLESS", ""));
        var source = new Source("provider", "🔥 Quattro VPN", servers)
        {
            Url = "https://preview.invalid/subscription",
            Expiry = new DateTimeOffset(2027, 1, 28, 12, 0, 0, TimeSpan.Zero)
        };
        var library = new Library { Sources = [source], Selected = servers[0].Id, ReduceMotion = true };
        library.General.Language = "ru";
        foreach (int width in new[] { 936, 416 })
        {
            var window = new MainWindow(library, preview: true)
            {
                ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Top = -20000, Left = -20000, Width = width, Height = 758
            };
            try
            {
                window.Show();
                // SourceInitialized constrains new windows to the monitor's work area.
                // This off-screen fixture must exercise the same sizes on smaller monitors.
                window.Width = width;
                window.Height = 758;
                Layout();
                Check(Math.Abs(window.Frame.ActualWidth - width) < 2 && window.Rows.Items.Count == 670,
                    "Expected one heading and 669 servers");
                var viewer = Descendants<ScrollViewer>(window.Rows).Single();
                var bar = Descendants<ScrollBar>(viewer).Single(b => b.Orientation == Orientation.Vertical && b.IsVisible);
                var track = (Track)bar.Template.FindName("PART_Track", bar);
                CheckGrip(atBottom: false);
                viewer.ScrollToBottom();
                Layout();
                CheckGrip(atBottom: true);
                var last = Row(669);
                Check(last.Tag as string == servers[^1].Id && Bounds(last).Bottom <= Bounds(viewer).Bottom + 1 &&
                    Descendants<Button>(last).Any(b => AutomationProperties.GetName(b) == "Эстония #669"),
                    "Final server is reachable and recycled with the correct title");
                viewer.ScrollToTop();
                Layout();
                CheckGrip(atBottom: false);

                var heading = Row(0);
                var buttons = Descendants<Button>(heading).OrderBy(b => Bounds(b).Left).ToArray();
                Check(buttons.Length == 4 && AutomationProperties.GetName(buttons[0]) == "Quattro VPN" &&
                    Descendants<Image>(buttons[0]).Single().Source == ((Image)SubscriptionMonogram.Create("Q")).Source &&
                    Descendants<TextBlock>(heading).Any(t => t.Text == "669"), "Clean subscription title, monogram and count");
                for (int i = 0; i < buttons.Length; i++)
                {
                    var rect = Bounds(buttons[i]);
                    Check(buttons[i].IsVisible && buttons[i].IsEnabled && rect.Width >= 28 &&
                        rect.Left >= 0 && rect.Right <= Bounds(bar).Left + 1 &&
                        (i == 0 || rect.Left >= Bounds(buttons[i - 1]).Right - 1),
                        $"Subscription button {i} has its own hit target");
                }

                var row = Row(1);
                var click = row.Children.OfType<Button>().Single(b => b.Tag as string == servers[0].Id);
                var more = row.Children.OfType<Button>().Single(b => Grid.GetColumn(b) == 1);
                click.Focus();
                Layout();
                var highlight = (Border)click.Template.FindName("Highlight", click);
                var selection = row.Children.OfType<Border>().Single();
                var latency = Descendants<LatencyIndicator>(click).Single();
                var frame = Bounds(highlight);
                var menu = Bounds(more);
                var name = Descendants<TextBlock>(click).Single(t => t.Text == window.Target.Text);
                var protocol = Descendants<TextBlock>(click).Single(t => t.Text == "VLESS");
                Check(window.Target.Text == "Авто | Самый быстрый" &&
                    AutomationProperties.GetName(click) == window.Target.Text, "Clean selected server in both views");
                Check(Grid.GetColumnSpan(click) == 2 && frame == Bounds(selection) && frame.Contains(menu) &&
                    frame.Left >= 0 && frame.Right <= Bounds(bar).Left + 1 &&
                    (!click.IsKeyboardFocused || highlight.BorderThickness.Left > 0),
                    "Focus outline follows the entire selection, including the menu");
                Check(name.ActualWidth > 0 && Bounds(name).Right <= Bounds(protocol).Left &&
                    Bounds(protocol).Right <= Bounds(latency).Left && Bounds(latency).Right <= menu.Left &&
                    latency.ActualWidth > 0 && Descendants<TextBlock>(latency).Any(t => t.Text == "24 мс"),
                    "Name, protocol, measured ping and menu fit in distinct columns");
                var center = more.TranslatePoint(new Point(more.ActualWidth / 2, more.ActualHeight / 2), row);
                var hit = row.InputHitTest(center) as DependencyObject;
                Check(hit == more || hit != null && more.IsAncestorOf(hit), "Menu receives input above the row button");
                Capture(window.Frame, width);

                window.Settings.Focus();
                viewer.ScrollToVerticalOffset(1240);
                Layout();
                double listOffset = viewer.VerticalOffset;
                Check(listOffset > 1000, "Scrolled down the server list");
                window.OpenSettings(0);
                Layout();
                var preferences = window.PreferencesWindow!;
                preferences.Scroll.ScrollToVerticalOffset(96);
                Layout();
                double formOffset = preferences.Scroll.VerticalOffset;
                preferences.BackBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
                Check(window.PreferencesWindow == null && window.MainContent.IsVisible &&
                    Math.Abs(viewer.VerticalOffset - listOffset) <= 1, "Back keeps the server list position");
                window.OpenSettings(0);
                Layout();
                preferences = window.PreferencesWindow!;
                Check(formOffset > 0 && Math.Abs(preferences.Scroll.VerticalOffset - formOffset) <= 1,
                    "Reopening settings restores the current page position");
                preferences.Commit();
                Layout();
                Check(window.PreferencesWindow == null && window.MainContent.IsVisible &&
                    Math.Abs(viewer.VerticalOffset - listOffset) <= 1, "Save keeps the server list position");
                if (width == 936 && SystemParameters.ClientAreaAnimation &&
                    Keyboard.Modifiers == ModifierKeys.None && SystemParameters.WheelScrollLines != 0)
                    CheckWheel(window, viewer);

                void CheckGrip(bool atBottom)
                {
                    var thumb = track.Thumb;
                    var grip = (Border)thumb.Template.FindName("Grip", thumb);
                    var rect = Bounds(thumb);
                    double gap = atBottom ? Bounds(track).Bottom - rect.Bottom : rect.Top - Bounds(track).Top;
                    Check(Math.Abs(gap) <= 1 && grip.ActualWidth >= 7 && grip.ActualHeight >= 47 &&
                        thumb.ActualHeight < track.ActualHeight / 2 && viewer.ScrollableHeight > viewer.ViewportHeight,
                        $"Scroll grip at {(atBottom ? "bottom" : "top")} has height {grip.ActualHeight} and gap {gap}");
                }
            }
            finally { window.Close(); }

            void Layout()
            {
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
            }
            Grid Row(int index)
            {
                var container = window.Rows.ItemContainerGenerator.ContainerFromIndex(index)
                    ?? throw new InvalidOperationException($"Missing row {index} at width {width}");
                return (Grid)Descendants<RowHost>(container).Single().Child;
            }
            Rect Bounds(FrameworkElement element) =>
                element.TransformToAncestor(window.Frame).TransformBounds(new Rect(element.RenderSize));
            void Check(bool success, string scenario)
            {
                if (!success) throw new InvalidOperationException($"Subscription at width {width}: {scenario}");
            }
        }
    }

    static void CheckWheel(MainWindow window, ScrollViewer viewer)
    {
        Motion.SetEnabled(window, true);
        window.Fabric.Update(WaveScene.Idle, true);
        double start = viewer.VerticalOffset;
        var frames = new DispatcherFrame();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var offsets = new HashSet<double>();
        var phases = new HashSet<double>();
        void Frame(object? sender, EventArgs args)
        {
            offsets.Add(viewer.VerticalOffset);
            phases.Add(window.Fabric.Phase);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        timer.Tick += (_, _) => frames.Continue = false;
        CompositionTarget.Rendering += Frame;
        try
        {
            timer.Start();
            viewer.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = Mouse.PreviewMouseWheelEvent });
            Dispatcher.PushFrame(frames);
        }
        finally
        {
            CompositionTarget.Rendering -= Frame;
            timer.Stop();
            window.Fabric.Update(WaveScene.Idle, false);
            Motion.SetEnabled(window, false);
        }
        Console.WriteLine($"669 rows: {offsets.Count} scroll positions, {phases.Count} wave phases in {watch.ElapsedMilliseconds} ms");
        if (offsets.Count < 3 || viewer.VerticalOffset <= start || phases.Count < 3)
            throw new InvalidOperationException("Wheel and fabric should advance together over multiple frames");
    }

    static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match) yield return match;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    static void Capture(FrameworkElement frame, int width)
    {
        if (Environment.GetEnvironmentVariable("VEIL_LAYOUT_SHOTS") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)frame.ActualWidth, (int)frame.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, $"list-669-{width}.png"));
        encoder.Save(output);
    }
}
