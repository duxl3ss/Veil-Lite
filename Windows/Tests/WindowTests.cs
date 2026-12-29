using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Veil.Windows.Tests;

public static class WindowTests
{
    internal static void CheckDesignCredit(SettingsWindow dialog)
    {
        dialog.UpdateLayout();
        var credit = Visuals<TextBlock>(dialog.Root)
            .Single(t => t.IsVisible && t.Text == "designed by duxl3ss");
        Rect Bounds(FrameworkElement element) =>
            element.TransformToAncestor(dialog.Root).TransformBounds(new Rect(element.RenderSize));
        var rect = Bounds(credit);
        bool Overlaps(FrameworkElement element)
        {
            var intersection = Rect.Intersect(rect, Bounds(element));
            return intersection.Width > 0 && intersection.Height > 0;
        }
        Check(credit.FlowDirection == FlowDirection.LeftToRight && credit.Opacity == 1 &&
              credit.Foreground is SolidColorBrush { Color.A: 255 } && credit.FontSize >= 11 &&
              credit.ActualWidth >= 90 && credit.ActualHeight >= credit.FontSize &&
              new Rect(dialog.Root.RenderSize).Contains(rect) &&
              dialog.Root.ActualHeight - rect.Bottom < 64 &&
              !Overlaps(dialog.ApplyBtn) && !Overlaps(dialog.CancelBtn) && !Overlaps(dialog.Notice),
              "Readable design credit in Settings, clear of notices and action buttons");
    }

    public static void Run()
    {
        Strings.Set("ru");
        var app = new App { TestHost = true };
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        Exception? dispatcherFailure = null;
        app.DispatcherUnhandledException += (_, e) =>
        {
            dispatcherFailure ??= e.Exception;
            e.Handled = true;
        };
        LatencyTests.Run();
        DisplayNameTests.Run();
        PlaybackPulseTests.Run();
        ChoiceTests.Run();
        CheckWaveResponse();
        // Run async button handlers in the same synchronization context as a real WPF click.
        app.Dispatcher.Invoke(CheckReactions, DispatcherPriority.Normal);
        app.Dispatcher.Invoke(SourceActionTests.Run, DispatcherPriority.Normal);
        app.Dispatcher.Invoke(ListLayoutTests.Run, DispatcherPriority.Normal);
        var profiles = Library.Preview();
        profiles.ReduceMotion = true;
        var window = Open(profiles);
        try
        {
            var source = profiles.Sources.Single();
            var now = DateTimeOffset.UtcNow;
            Check(MainWindow.NextReleaseCheck(now, null) == TimeSpan.FromSeconds(15) &&
                MainWindow.NextReleaseCheck(now, now.AddHours(-2)) == TimeSpan.FromHours(22) &&
                MainWindow.NextReleaseCheck(now, now.AddDays(1)) == TimeSpan.FromSeconds(15), "Daily release interval");
            window.OfferRelease("v1.2.3");
            Layout(window);
            Check(window.ReleaseBar.IsVisible && window.ReleaseText.Text.Contains("v1.2.3") && window.Connect.IsEnabled,
                "Offer is non-modal");
            Click(window.ReleaseLater);
            Check(!window.ReleaseBar.IsVisible && window.Connect.IsEnabled, "Update is optional");
            int count = source.Servers.Count + 1;
            Check(window.Rows.Items.Count == count && window.Connect.IsEnabled, "Initial list");
            var unchangedRow = Row("Хельсинки");
            Click(Row("Франкфурт"));
            Check(Row("Хельсинки") == unchangedRow, "Selection keeps unrelated rows and their animations");
            Check(profiles.Selected == "DE" && window.Target.Text == "Франкфурт"
                  && window.Status.Text == "Отключено" && !window.Notice.IsVisible, "Select without connecting");

            window.Query.Text = "  тОкиО  ";
            Layout(window);
            Check(window.Rows.Items.Count == 2 && Row("Токио").IsVisible, "Case-insensitive city filter");
            KeyPress(window, Key.Return);
            Check(profiles.Selected == "DE" && !window.Notice.IsVisible, "Enter ignores an invisible selection");
            Click(window.ClearQuery);
            Check(window.Query.Text == "" && window.Rows.Items.Count == count, "Reset search");
            window.Query.Text = "vless";
            Check(window.Rows.Items.Count == 3, "Protocol search");
            KeyPress(window, Key.Escape);
            Check(window.Rows.Items.Count == count && window.Query.Text == "", "Escape clears search");
            window.Query.Text = "no matching server";
            Check(window.Empty.IsVisible && window.Rows.Items.Count == 0, "Empty search");
            Click(window.EmptyAction);
            Check(!window.Empty.IsVisible && window.Rows.Items.Count == count, "Reset filters");

            Click(Row(source.Name));
            Check(window.Rows.Items.Count == 1 && profiles.Collapsed.Contains(source.Id), "Collapse subscription");
            KeyPress(window, Key.Return);
            Check(!window.Notice.IsVisible, "Enter ignores a collapsed selection");
            Click(Row(source.Name));
            Check(window.Rows.Items.Count == count && profiles.Selected == "DE", "Expand preserves selection");

            window.MarkAllVisible();
            Layout(window);
            Check(window.BulkActions.IsVisible && window.MarkedCount.Text == "Выбрано: 6", "Select visible manual profiles");
            KeyPress(window, Key.Return);
            Check(!window.Notice.IsVisible, "Enter skips marked servers");
            window.Query.Text = "Токио";
            Layout(window);
            Check(window.MarkedCount.Text == "Выбрано: 1", "Hidden rows leave deletion set");
            KeyPress(window, Key.Escape);
            Check(!window.BulkActions.IsVisible && window.Query.Text.Length > 0, "Escape ends bulk selection first");
            Click(window.ClearQuery);

            Click(window.Tun);
            Check(profiles.Tun && window.Slide.X > 0 && !window.Slide.HasAnimatedProperties
                && window.Fabric.Scene == WaveScene.Tunnel, "TUN without motion");
            Click(window.Proxy);
            Check(!profiles.Tun && window.Slide.X == 0 && !window.Slide.HasAnimatedProperties, "Proxy without motion");
            Click(window.Connect);
            Check(window.Notice.IsVisible && window.Status.Text == "Отключено", "Preview blocks connection");
            KeyPress(window, Key.Escape);
            Check(!window.Notice.IsVisible, "Dismiss notice");
            foreach (int width in new[] { 416, 450, 570, 750, 936, 1250 })
            {
                window.Width = width;
                window.Height = width == 416 ? 480 : 730;
                Layout(window);
                Check(Math.Abs(window.ActualWidth - width) < 2 && window.Rows.ActualHeight > 30, $"Layout at {width}");
                foreach (FrameworkElement control in new FrameworkElement[] { window.Connect, window.ModeBox, window.Query, window.Add })
                {
                    var position = control.TranslatePoint(new Point(), window.Frame);
                    Check(control.IsVisible && control.ActualWidth > 0 && position.X >= -1
                          && position.X + control.ActualWidth <= window.Frame.ActualWidth + 1, $"{control.Name} at {width}");
                }
            }
        }
        finally { window.Close(); }

        var empty = Open(new Library());
        try
        {
            Check(empty.Empty.IsVisible && empty.Rows.Items.Count == 0 && !empty.Connect.IsEnabled
                  && !empty.Test.IsEnabled && empty.Add.IsEnabled, "First launch");
        }
        finally { empty.Close(); }

        CheckLongLabels();

        var editor = new ImportWindow("https://example.invalid/subscription", edit: true)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Top = -20000,
            Left = -20000
        };
        try
        {
            editor.Show();
            Layout(editor);
            Check(!Buttons(editor).Single(b => AutomationProperties.GetName(b) == "Сохранить").IsEnabled,
                "Editing a manual profile must not fetch a subscription");
        }
        finally { editor.Close(); }

        CheckTypographyAndMotion();
        app.Dispatcher.Invoke(CheckSettings, DispatcherPriority.Normal);
        app.Dispatcher.Invoke(SurfaceLocalizationTests.Run, DispatcherPriority.Normal);
        app.Dispatcher.Invoke(LocalizationTests.RunSettings, DispatcherPriority.Normal);
        if (dispatcherFailure != null) throw new InvalidOperationException("WPF event failed", dispatcherFailure);

        Button Row(string name) => Buttons(window.Rows).First(b => AutomationProperties.GetName(b) == name);
    }

    private static void CheckSettings()
    {
        var profiles = Library.Preview();
        profiles.ReduceMotion = true;
        var window = Open(profiles);
        try
        {
            double y = window.Brand.TranslatePoint(new Point(), window.Frame).Y;
            Check(y >= 16, "Wordmark has room above");
            void CheckWordmark(Panel panel)
            {
                var name = Visuals<TextBlock>(panel).Single();
                var visible = string.Concat(name.Inlines.OfType<Run>().Select(run => run.Text));
                Check(window.Title == "Veil Lite" && visible == window.Title && AutomationProperties.GetName(name) == visible,
                    $"Product name in title '{window.Title}', wordmark '{visible}' and accessibility label '{AutomationProperties.GetName(name)}'");
            }
            CheckWordmark((Panel)window.Brand.Parent);
            var shade = (LinearGradientBrush)window.FindResource("VeilShade");
            Check(shade.GradientStops.All(stop => stop.Color.R < 32 && stop.Color.G < 32 && stop.Color.B < 32),
                "No white bands between dark gradient stops");
            Click(window.Tun); Click(window.Proxy);
            Check(window.Brand.RenderTransform.Value.IsIdentity && window.Brand.ActualWidth == 18 &&
                  window.Brand.TranslatePoint(new Point(), window.Frame).Y == y, "Fixed-size brand");
            var originalSize = window.Frame.RenderSize;
            Click(window.Settings);
            var dialog = window.PreferencesWindow!;
            Layout(dialog);
            Check(Window.GetWindow(dialog) == window && !window.MainContent.IsVisible &&
                  window.Frame.RenderSize == originalSize && dialog.Root.RenderSize == originalSize,
                  "Settings replace the whole client area in the same window");
            Check(dialog.IsVisible && dialog.CurrentPage == 0 && !dialog.Silk.IsRunning, "Open settings with reduced motion");
            CheckWordmark(dialog.Wordmark);
            CheckBox Rus() => Visuals<CheckBox>(dialog.Form).Single(box => AutomationProperties.GetName(box) == "RUS");
            void ToggleRus()
            {
                var peer = new CheckBoxAutomationPeer(Rus());
                ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
                Layout(dialog);
            }
            var output = Environment.GetEnvironmentVariable("VEIL_LAYOUT_SHOTS");
            void Capture(string title, FrameworkElement? surface = null)
            {
                if (string.IsNullOrEmpty(output)) return;
                var target = surface ?? dialog.Root;
                var image = new System.Windows.Media.Imaging.RenderTargetBitmap((int)target.ActualWidth, (int)target.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(target);
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
                using var file = System.IO.File.Create(System.IO.Path.Combine(output, title + ".png"));
                encoder.Save(file);
            }
            foreach (var width in new[] { 904, 548, 416, 1112 })
            {
                window.Width = width;
                window.Height = width < 600 ? 580 : 704;
                for (int page = 0; page < 7; page++)
                {
                    dialog.ShowPage(page);
                    Layout(dialog);
                    CheckDesignCredit(dialog);
                    Check(dialog.Form.Children.Count > 0 && dialog.CurrentPage == page &&
                        dialog.ApplyBtn.IsVisible && dialog.Scroll.ViewportWidth > (width < 500 ? 320 : 360), $"Page {page}, width {width}");
                    if (width == 904 || page is 0 or 1 or 3) Capture($"settings-{page}-{width}");
                    if (page == 0)
                        Check(Visuals<CheckBox>(dialog.Form).Single(b => AutomationProperties.GetName(b) == "Проверять обновления на GitHub").IsChecked == true,
                            "Release notification preference");
                    if (page == 1)
                    {
                        Check(!Buttons(dialog.Form).Single(b => AutomationProperties.GetName(b) == "Служба Veil Lite").IsEnabled,
                            "No administrative action in preview");
                        var rus = Rus();
                        Check(rus.IsChecked == false && rus.IsTabStop && rus.Focusable &&
                            AutomationProperties.GetHelpText(rus).Contains("реальный IP"), "RUS off and explained");
                        var flag = Visuals<System.Windows.Shapes.Rectangle>(rus)
                            .Single(r => AutomationProperties.GetName(r) == CountryFlag.Name("RU"));
                        Check(flag.Fill is ImageBrush && flag.ActualWidth > 0 &&
                            Visuals<TextBlock>(rus).Any(t => t.Text == "Экспериментально" && t.IsVisible),
                            "RUS flag and experimental label");
                        var mode = dialog.Draft.Tun;
                        var preset = dialog.Draft.Routing.Preset;
                        ToggleRus();
                        Check(dialog.Draft.Routing.RusDirect && !profiles.Routing.RusDirect &&
                            dialog.Draft.Tun == mode && dialog.Draft.Routing.Preset == preset &&
                            !flag.RenderTransform.HasAnimatedProperties, "RUS draft preserves mode, rules and reduced motion");
                        Capture($"settings-rus-{width}");
                        ToggleRus();
                        Check(!dialog.Draft.Routing.RusDirect, "RUS can be switched off again");
                    }
                }
            }
            dialog.ShowPage(0);
            Layout(dialog);
            Click(Buttons(dialog.Form).First(b => AutomationProperties.GetName(b) == "Светлая"));
            Check(Appearance.Light && profiles.General.Theme == ClientTheme.Dark, "Theme is previewed before commit");
            CheckDesignCredit(dialog);
            Capture("settings-light");
            Click(Buttons(dialog.Form).First(b => AutomationProperties.GetName(b) == "AMOLED"));
            Check(Appearance.Active == ClientTheme.Amoled, "AMOLED preview");
            CheckDesignCredit(dialog);
            Click(dialog.Fold);
            Check(dialog.Rail.ActualWidth < 80, "Collapse settings sidebar");
            CheckDesignCredit(dialog);
            Click(dialog.Fold);
            window.Width = window.MinWidth;
            Layout(dialog);
            CheckDesignCredit(dialog);
            window.Width = 548;
            dialog.FontSize *= 1.25;
            Layout(dialog);
            CheckDesignCredit(dialog);
            Check(dialog.ApplyBtn.ActualWidth >= 120 && dialog.Scroll.ViewportWidth > 368, "Compact settings at 125 percent");
            dialog.ShowPage(1);
            Layout(dialog);
            ToggleRus();
            KeyPress(window, Key.Escape);
            Check(!profiles.Routing.RusDirect && !window.RusIndicator.IsVisible && !Appearance.Light &&
                window.PreferencesWindow == null, "Cancel restores RUS, other settings and theme");
            Check(window.MainContent.IsVisible && window.Width == 548, "Cancel restores list at current width");
            window.OfferRelease("v1.2.3");
            Layout(window);
            Capture("release-notice", window.Frame);
            Click(window.ReleaseLater);
            window.OpenSettings(1);
            dialog = window.PreferencesWindow!;
            Layout(dialog);
            ToggleRus();
            dialog.Draft.Mtu = 100;
            Click(dialog.ApplyBtn);
            Check(dialog.IsVisible && dialog.Notice.Text.Length > 0 && profiles.Mtu == 1500 &&
                !profiles.Routing.RusDirect && dialog.Draft.Routing.RusDirect, "Invalid MTU also prevents a partial RUS commit");
            CheckDesignCredit(dialog);
            Capture("settings-invalid-mtu");
            dialog.Draft.Mtu = 1440;
            dialog.Draft.PingMode = PingMode.Icmp;
            dialog.Draft.General.CheckForReleases = false;
            dialog.Draft.ReduceMotion = false;
            Click(dialog.ApplyBtn);
            Check(window.PreferencesWindow == null && profiles.Mtu == 1440 && profiles.Routing.RusDirect
                  && !profiles.General.CheckForReleases && profiles.PingMode == PingMode.Icmp, "Commit settings");
            Layout(window);
            Check(window.RusIndicator.IsVisible && window.RusIndicator.ToolTip?.ToString()?.Contains("реальный IP") == true,
                "Visible RUS reminder on the main screen");
            Capture("settings-rus-main", window.Frame);
            window.OpenSettings(1);
            dialog = window.PreferencesWindow!;
            Layout(dialog);
            Check(Rus().IsChecked == true, "Saved RUS state on reopen");
            dialog.ShowPage(2);
            dialog.ShowPage(6);
            dialog.ShowPage(0);
            Check(dialog.Silk.IsRunning == SystemParameters.ClientAreaAnimation, "Animation preference after reopening");
            Check(dialog.Travel.HasAnimatedProperties == SystemParameters.ClientAreaAnimation, "Navigation reversal");
            Layout(dialog);
            dialog.Close();
            Check(!dialog.Silk.IsRunning, "Closing settings stops animation");
            RoutingWindowTests.Run(window);
            Check(Strings.Set("en") == "en" && Strings.L("Настройки") == "Settings", "English strings");
            Check(Strings.Set("de") == "de" && Strings.L("Настройки") != "Settings", "Bundled translations");
            foreach (string code in new[] { "ar", "zh", "hi", "fr", "tr", "es", "pt", "ja", "id" })
            {
                Strings.Set(code);
                Check(Strings.L("Настройки") is not ("Настройки" or "Settings"), $"Resources for {code}");
            }
            Strings.Set("ru");
        }
        finally { window.PreferencesWindow?.Close(); window.Close(); }
    }

    private static void CheckWaveResponse()
    {
        var wave = new WaveResponse();
        var idle = wave.Current;
        var phase = wave.Phase;
        wave.SetScene(WaveScene.Tunnel, true);
        Check(wave.Phase == phase && wave.Current == idle, "No jump on a mode change");
        wave.Advance(.05);
        Check(wave.Phase > phase && wave.Current.Tint != idle.Tint && wave.Current.Height != idle.Height
            && wave.Current.Speed != idle.Speed, "Changing mode affects color, shape and tempo");
        wave.Respond(WaveAction.Search);
        wave.Advance(.05);
        Check(wave.Ripple != 0, "Search response");
        wave.Respond(WaveAction.Error);
        wave.SetScene(WaveScene.Idle, true);
        wave.Advance(.1);
        Check(wave.Current.Tint.X > wave.Current.Tint.Y, "Error remains visible through a scene change");
        for (int i = 0; i < 80; i++) wave.Advance(.05);
        Check(wave.Ripple == 0 && Math.Abs(wave.Current.Speed - idle.Speed) < .001
              && (wave.Current.Tint - idle.Tint).Length() < .01, "Error fades back to the current scene");
        wave.SetScene(WaveScene.Switching, true);
        wave.SetScene(WaveScene.Connected, true);
        wave.Advance(.05);
        Check(wave.Ripple != 0, "Fast server switch still gets feedback");
        wave.SetScene(WaveScene.Idle, false);
        Check(wave.Ripple == 0 && wave.Current == idle, "Disabling motion clears pending cues");
        wave.SetScene(WaveScene.Connected, false);
        var silent = wave.Current;
        wave.Advance(1d / 60, new(.7, .9));
        Check(wave.Current.Speed > silent.Speed && wave.Current.Height > silent.Height &&
              wave.Current.Tint.X > silent.Tint.X && wave.Ripple > 0, "Audio lifts and brightens the moving fabric");
        for (int i = 0; i < 240; i++) wave.Advance(1d / 120);
        Check(wave.Ripple == 0 && Math.Abs(wave.Current.Height - silent.Height) < .001,
            "Audio fades back to the connected wave");
    }

    private static void CheckReactions()
    {
        Check(MainWindow.ExpiryTone(TimeSpan.FromDays(8)) == Ui.Quiet
              && MainWindow.ExpiryTone(TimeSpan.FromDays(7)) == Ui.Amber
              && MainWindow.ExpiryTone(TimeSpan.FromHours(24)) == Ui.Coral, "Expiry warning thresholds");
        var profiles = Library.Preview();
        var window = Open(profiles);
        try
        {
            window.Width = 936;
            Layout(window);
            Click(Buttons(window.Rows).First(b => AutomationProperties.GetName(b) == "В избранное"));
            Check(profiles.All.Count(s => s.Pinned) == 1, "Quick favorite");
            Click(Buttons(window.Rows).Single(b => AutomationProperties.GetName(b) == "Убрать из избранного"));
            Check(!profiles.All.Any(s => s.Pinned) && profiles.Selected == "NL", "Favorite preserves selection");
            Click(window.Test);
            Check(window.TaskTrack.IsVisible && window.Fabric.Scene == WaveScene.Testing
                && AutomationProperties.GetName(window.Test) == "Отменить проверку пинга", "Measurement feedback");
            Click(window.Test);
            WaitForResults();
            Click(window.Test);
            WaitForResults();

            void WaitForResults()
            {
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) =>
                {
                    if (!window.TaskTrack.IsVisible || elapsed.ElapsedMilliseconds >= 3500) frame.Continue = false;
                };
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }
                Layout(window);
                Check(!window.TaskTrack.IsVisible && window.Fabric.Scene == WaveScene.Idle
                      && window.Rows.Items.Count == 7 && window.Counter.Text == "Серверов: 6",
                      $"After measurements: {window.TaskTrack.Visibility}, {window.Fabric.Scene}, {window.Counter.Text}");
                var readings = Buttons(window.Rows).SelectMany(b =>
                    b.Content is Grid grid ? grid.Children.OfType<ContentControl>() : [])
                    .Select(slot => slot.Content).OfType<LatencyIndicator>().ToArray();
                Check(readings.Length >= 4 && readings.All(r => r.ToolTip is string hint && hint.Contains("мс")),
                    "Measured rows keep a result when cancelled or completed");
            }
        }
        finally { window.Close(); }
    }

    private static void CheckLongLabels()
    {
        const string title = "Франкфурт-на-Майне  ·  Резервный сервер с дополнительным маршрутом  ·  № 123";
        var profiles = Library.Preview();
        var servers = profiles.Sources[0].Servers;
        servers[0] = servers[0] with { Name = title, Pinned = true, Tags = ["Очень длинная пользовательская метка"] };
        profiles.Sources[0] = profiles.Sources[0] with { Name = "Подписка " + title, Url = "https://example.invalid/list" };
        profiles.Entry = servers[1].Id;
        var window = Open(profiles);
        try
        {
            window.Width = 416;
            window.Height = 650;
            Layout(window);
            window.FontSize *= 1.25;
            window.Target.FontSize *= 1.25;
            window.Detail.FontSize *= 1.25;
            window.Status.FontSize *= 1.25;
            Layout(window);
            Check(window.Target.Text == title && window.Target.TextTrimming == TextTrimming.CharacterEllipsis &&
                  window.Target.ActualWidth <= window.Target.MaxWidth + 1, "Long profile name");
            var menu = Buttons(window.Rows).Single(b => AutomationProperties.GetName(b) == "Действия с сервером " + title);
            foreach (var control in new FrameworkElement[] { window.Detail, window.ModeBox, menu })
            {
                var edge = control.TranslatePoint(new Point(control.ActualWidth, control.ActualHeight), window.Frame);
                Check(control.IsVisible && edge.X <= window.Frame.ActualWidth + 1 && edge.Y <= window.Frame.ActualHeight + 1,
                    "Long labels at 125% text size in compact window");
            }
            Check(window.Connect.TranslatePoint(new Point(), window.Frame).Y + window.Connect.ActualHeight
                  < window.Tools.TranslatePoint(new Point(), window.Frame).Y, "Connect button clears search");
            window.MarkAllVisible();
            Layout(window);
            Check(!window.BulkActions.IsVisible, "Subscription rows cannot be deleted with Ctrl+A");
        }
        finally { window.Close(); }
    }

    private static MainWindow Open(Library profiles)
    {
        profiles.General.Language = "ru";
        var window = new MainWindow(profiles, preview: true)
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Top = -20000,
            Left = -20000
        };
        window.Show();
        Layout(window);
        return window;
    }

    private static IEnumerable<Button> Buttons(DependencyObject node) => Visuals<Button>(node);

    private static IEnumerable<T> Visuals<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T element) yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            foreach (var child in Visuals<T>(VisualTreeHelper.GetChild(node, i))) yield return child;
    }

    private static void Click(Button button)
    {
        Check(button.IsVisible && button.IsEnabled, $"Cannot click {AutomationProperties.GetName(button)}");
        var window = Window.GetWindow(button)!;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(window);
    }

    private static void KeyPress(Window window, Key key)
    {
        window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Layout(window);
    }

    private static void Layout(FrameworkElement window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    private static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"Window test failed: {scenario}");
    }

    private static void CheckTypographyAndMotion()
    {
        var profiles = Library.Preview();
        profiles.ReduceMotion = false;
        var window = Open(profiles);
        try
        {
            CheckFace(window.Status, "Manrope");
            CheckFace(window.Target, "Golos Text");
            CheckFace(window.Query, "Golos Text");

            var wave = window.Fabric;
            bool enabled = SystemParameters.ClientAreaAnimation;
            Check(wave.IsRunning == enabled, "Wave honors Windows animation preference");
            CheckPressFeedback(window, enabled);
            if (enabled)
            {
                var start = wave.Phase;
                var frame = new DispatcherFrame();
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) =>
                {
                    if (wave.Phase != start || elapsed.ElapsedMilliseconds >= 1500) frame.Continue = false;
                };
                timer.Start();
                try { Dispatcher.PushFrame(frame); }
                finally { timer.Stop(); }
                Check(double.IsFinite(start) && double.IsFinite(wave.Phase) && wave.Phase != start, "Wave advances while visible");
                Click(window.Tun);
                Check(window.Slide.HasAnimatedProperties, "Mode switch animates");
                Click(window.Proxy);
                Check(!profiles.Tun, "Mode switch accepts rapid reversal");
            }

            window.WindowState = WindowState.Minimized;
            Layout(window);
            Check(!wave.IsRunning, "Minimizing pauses the wave");
            window.WindowState = WindowState.Normal;
            Layout(window);
            Check(wave.IsRunning == enabled, "Restoring from minimized honors animation settings");
            window.Hide();
            Layout(window);
            Check(!wave.IsRunning, "Hidden wave stops");
            window.Show();
            Layout(window);
            Check(wave.IsRunning == enabled, "Restored wave honors Windows animation preference");
        }
        finally { window.Close(); }

        profiles.ReduceMotion = true;
        var reduced = Open(profiles);
        try
        {
            Check(!reduced.Fabric.IsRunning, "Reduce motion disables the wave");
            CheckPressFeedback(reduced, false);
        }
        finally { reduced.Close(); }
    }

    private static void CheckPressFeedback(MainWindow window, bool enabled)
    {
        var button = window.Connect;
        var surface = (Grid)button.Template.FindName("Surface", button);
        var hover = (Border)button.Template.FindName("Hover", button);
        Check(Motion.GetEnabled(surface) == enabled, "Button inherits motion setting");
        Motion.SetHovered(hover, true);
        Motion.SetPressed(surface, true);
        Check(hover.HasAnimatedProperties == enabled, "Hover follows motion setting");
        Check(surface.RenderTransform.HasAnimatedProperties == enabled, "Press follows motion setting");
        Motion.SetPressed(surface, false);
        Motion.SetHovered(hover, false);
        Check((double)hover.GetAnimationBaseValue(UIElement.OpacityProperty) == 0, "Hover resets");
        var dialog = new Border();
        Motion.Follow(dialog, window);
        Check(Motion.GetEnabled(dialog) == enabled, "Popup follows owner");
    }

    private static void CheckFace(FrameworkElement element, string expected)
    {
        // A pack URI in FontFamily.Source can look right even when WPF fell back to another font.
        var typeface = new Typeface(TextElement.GetFontFamily(element), TextElement.GetFontStyle(element),
            TextElement.GetFontWeight(element), TextElement.GetFontStretch(element));
        if (!typeface.TryGetGlyphTypeface(out var face))
            throw new InvalidOperationException($"Cannot resolve {expected} for {element.Name}");
        Check(face.FamilyNames.Values.Any(name => name.Equals(expected, StringComparison.OrdinalIgnoreCase)),
            $"{element.Name} expected {expected}, got {string.Join(", ", face.FamilyNames.Values)}");
        Check("ОтключеноАмстердамПоискЁж".All(c => face.CharacterToGlyphMap.TryGetValue(c, out var glyph) && glyph != 0),
            $"{element.Name} uses {expected} for Cyrillic");
    }
}
