using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Veil.Windows;

public partial class App : Application
{
    public const string DisplayName = "Veil Lite";
    internal bool TestHost { get; init; }
    private Mutex? instance;
    private EventWaitHandle? restore;
    private RegisteredWaitHandle? listener;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (TestHost) return;
        string? link = null;
        if (e.Args.Contains("--subscription"))
        {
            if (e.Args is not ["--subscription", var input] || !SubscriptionLinks.Valid(input))
            { Shutdown(2); return; }
            link = input;
        }
        Strings.Set("system");
        base.OnStartup(e);

        int captureIndex = Array.IndexOf(e.Args, "--capture");
        bool capture = captureIndex >= 0;
        bool measure = e.Args is ["--measure-startup"];
        bool preview = measure || capture || e.Args.Contains("--preview");
        if (capture)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                args.Handled = true;
                CaptureFailed(args.Exception);
            };
        }

        try
        {
            if (!preview && !IsPrimary())
            {
                if (link != null)
                {
                    try { SubscriptionLinks.Send(SubscriptionLinks.PipeName, link).GetAwaiter().GetResult(); }
                    catch { Shutdown(1); return; }
                }
                Shutdown();
                return;
            }
            bool empty = capture && e.Args.Contains("--empty");
            Library profiles = empty ? new Library() : preview ? Library.Preview() : Vault.Default.Load();
            var window = new MainWindow(profiles, preview);
            MainWindow = window;
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (measure)
            {
                // Exercise creation and first render without loading profiles or changing the system proxy.
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.ShowActivated = window.ShowInTaskbar = false;
                window.Left = window.Top = -20000;
                window.ContentRendered += (_, _) => Shutdown(0);
            }
            if (capture)
            {
                string? directory = e.Args.ElementAtOrDefault(captureIndex + 1);
                if (string.IsNullOrEmpty(directory) || !Path.IsPathFullyQualified(directory))
                    throw new ArgumentException(Strings.L("Для --capture нужен абсолютный путь к папке"));
                Directory.CreateDirectory(directory);
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.ShowActivated = window.ShowInTaskbar = false;
                window.Left = window.Top = -20000;
                window.ContentRendered += CaptureOnce;
                async void CaptureOnce(object? sender, EventArgs args)
                {
                    window.ContentRendered -= CaptureOnce;
                    try
                    {
                        await CaptureAsync(window, directory, empty);
                        Shutdown(0);
                    }
                    catch (Exception ex) { CaptureFailed(ex); }
                }
            }
            window.Show();
            if (!preview) window.SyncLinks();
            if (link != null) Dispatcher.InvokeAsync(() => window.OfferLink(link));
            if (preview && !capture && e.Args.Contains("--settings")) window.OpenSettings(0);
            if (restore != null)
                listener = ThreadPool.RegisterWaitForSingleObject(restore,
                    (_, _) => Dispatcher.InvokeAsync(() => window.Restore()), null, Timeout.Infinite, false);
        }
        catch (Exception ex)
        {
            if (measure) { Shutdown(1); return; }
            if (capture) { CaptureFailed(ex); return; }
            // Never replace an inaccessible encrypted profile store with an empty one.
            MessageBox.Show(Strings.L("Не удалось открыть Veil Lite. Проверьте доступ к локальным данным приложения."),
                DisplayName, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK,
                Strings.Current == "ar" ? MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading : MessageBoxOptions.None);
            Shutdown(1);
        }
    }

    private bool IsPrimary()
    {
        var scope = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true };
        restore = new EventWaitHandle(false, EventResetMode.AutoReset, "VeilLite.Windows.Restore", scope);
        instance = new Mutex(false, "VeilLite.Windows.Primary", scope, out bool first);
        if (!first) restore.Set();
        return first;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        restore?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private static async Task CaptureAsync(MainWindow window, string directory, bool empty)
    {
        foreach (var (width, height) in new[] { (936, 758), (450, 730), (1250, 758) })
        {
            window.Width = width;
            window.Height = height;
            window.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window.Frame);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            string name = (empty ? "Veil-empty-" : "Veil-") + width + ".png";
            using var output = File.Create(Path.Combine(directory, name));
            encoder.Save(output);
        }
    }

    private void CaptureFailed(Exception error)
    {
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "VeilCapture.log"), error + Environment.NewLine); }
        catch (Exception) { /* Exit code remains available if TEMP cannot be written. */ }
        Shutdown(1);
    }
}
