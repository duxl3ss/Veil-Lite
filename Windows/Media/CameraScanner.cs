using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FlashCap;
using static Veil.Windows.Ui;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal static class CameraScanner
{
    // Called only by the explicit camera action. No frames are persisted or sent anywhere.
    public static async Task<string?> ScanAsync(Window owner)
    {
        var dialog = new Window
        {
            FlowDirection = owner.FlowDirection,
            Language = owner.Language,
            Owner = owner,
            Title = L("Сканирование QR-кода"),
            Width = 524,
            Height = 444,
            MinWidth = 320,
            MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(19, 20, 23)),
            ShowInTaskbar = false
        };
        dialog.SetResourceReference(FrameworkElement.StyleProperty, "Surface");
        Motion.Follow(dialog, owner);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var heading = Columns(20, 8, -1).Space(0, 0, 0, 12);
        heading.Put(Symbol("qr", 20, Ice));
        heading.Put(Label(L("Наведите камеру на QR-код"), 17, Ink, true), 2);
        var preview = new Image { FlowDirection = FlowDirection.LeftToRight, Stretch = Stretch.Uniform };
        var progress = new DialogProgress { HorizontalAlignment = HorizontalAlignment.Center };
        progress.Start(L("Включение камеры…"));
        var feed = new Grid();
        feed.Put(preview);
        feed.Put(progress);
        var cancel = new Button
        {
            Content = L("Отмена"),
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Width = 100,
            Height = 32,
            Margin = new Thickness(0, 12, 0, 0)
        };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(cancel, Dock.Bottom);
        panel.Children.Add(heading);
        panel.Children.Add(cancel);
        panel.Children.Add(feed);
        dialog.Content = panel;
        DialogMotion.Enter(dialog, panel);

        using var lifetime = new CancellationTokenSource();
        string? text = null;
        bool unreadable = false;
        Task capture = Task.CompletedTask;
        var token = lifetime.Token;
        void Close()
        {
            if (dialog.IsVisible) dialog.Close();
        }

        async Task CaptureAsync()
        {
            try
            {
                var devices = await new CaptureDevices().GetDescriptorsAsync(token);
                var source = devices.SelectMany(d => d.Characteristics.Select(c => (Camera: d, Format: c)))
                    .Where(s => s.Format.PixelFormat != FlashCap.PixelFormats.Unknown &&
                                s.Format.Width is >= 320 and <= 1920 && s.Format.Height is >= 240 and <= 1080)
                    .OrderBy(s => Math.Abs(s.Format.Width - 960)).FirstOrDefault();
                if (source.Camera is null) throw new InvalidOperationException();
                long next = 0;
                int errors = 0;
                using var camera = await source.Camera.OpenAsync(source.Format, scope =>
                {
                    if (token.IsCancellationRequested || Environment.TickCount64 < next) return;
                    next = Environment.TickCount64 + 100;
                    try
                    {
                        using var stream = new MemoryStream(scope.Buffer.CopyImage());
                        var result = QrCodec.Decode(stream, cameraFrame: true, out var frame);
                        errors = 0;
                        _ = dialog.Dispatcher.InvokeAsync(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            if (preview.Source == null && frame != null)
                            {
                                progress.Visibility = Visibility.Collapsed;
                                DialogMotion.FadeIn(preview);
                            }
                            preview.Source = frame;
                            if (string.IsNullOrWhiteSpace(result)) return;
                            text = result;
                            Close();
                        });
                    }
                    catch (Exception)
                    {
                        if (++errors == 10) _ = dialog.Dispatcher.InvokeAsync(() =>
                        {
                            if (token.IsCancellationRequested) return;
                            unreadable = true;
                            Close();
                        });
                    }
                }, token);
                await camera.StartAsync(token);
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { await camera.StopAsync(); }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception)
            {
                _ = dialog.Dispatcher.InvokeAsync(Close);
                throw new InvalidOperationException(L("Не удалось открыть камеру. Проверьте подключение и разрешения Windows."));
            }
        }

        dialog.ContentRendered += (_, _) => capture = Task.Run(CaptureAsync);
        try { dialog.ShowDialog(); }
        finally
        {
            lifetime.Cancel();
            await capture;
        }
        if (unreadable) throw new InvalidOperationException(L("Не удалось получить изображение с камеры"));
        return text;
    }
}
