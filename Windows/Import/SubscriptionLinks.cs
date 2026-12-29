using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;

namespace Veil.Windows;

internal enum LinkRegistration { Unused, Ours, Other }

internal static class SubscriptionLinks
{
    const string Key = @"Software\Classes\veil";
    const string CommandKey = @"shell\open\command";
    const string Marker = "VeilLite.Windows";
    const int MaxLength = 16384;
    internal const string Error = "Не удалось изменить обработчик ссылок. Проверьте приложения по умолчанию в Windows.";
    internal static string PipeName
    {
        get
        {
            using var self = Process.GetCurrentProcess();
            return $"VeilLite.Add.{TunnelManager.Account.Value}.{self.SessionId}";
        }
    }
    static string Command => $"\"{Environment.ProcessPath}\" --subscription \"%1\"";

    internal static LinkRegistration Registration
    {
        get
        {
            using var ours = Registry.CurrentUser.OpenSubKey(Key);
            if (ours == null)
            {
                using var registered = Registry.ClassesRoot.OpenSubKey("veil");
                return registered == null ? LinkRegistration.Unused : LinkRegistration.Other;
            }
            using var command = ours.OpenSubKey(CommandKey);
            return string.Equals(ours.GetValue(Marker) as string, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(command?.GetValue(null) as string, Command, StringComparison.OrdinalIgnoreCase)
                && ours.GetValue("URL Protocol") is string ? LinkRegistration.Ours : LinkRegistration.Other;
        }
    }

    internal static void Register(bool enable)
    {
        var state = Registration;
        if (state == LinkRegistration.Other) throw new InvalidOperationException();
        if (enable == (state == LinkRegistration.Ours)) return;
        if (enable)
        {
            using var root = Registry.CurrentUser.CreateSubKey(Key);
            if (root.ValueCount != 0 || root.SubKeyCount != 0) throw new InvalidOperationException();
            try
            {
                root.SetValue(Marker, Environment.ProcessPath!);
                root.SetValue("", "URL:Veil Lite");
                using var key = root.CreateSubKey(CommandKey);
                key.SetValue("", Command);
                root.SetValue("URL Protocol", "");
            }
            catch { Clear(root); throw; }
        }
        else
        {
            using var root = Registry.CurrentUser.OpenSubKey(Key, true) ?? throw new IOException();
            Clear(root);
        }
        SHChangeNotify(0x08000000, 0, 0, 0);
    }

    // Only remove values and empty keys created by Veil Lite. Preserve unrelated registrations.
    static void Clear(RegistryKey root)
    {
        using (var command = root.OpenSubKey(CommandKey, true))
            command?.DeleteValue("", false);
        foreach (var name in new[] { "URL Protocol", "", Marker }) root.DeleteValue(name, false);
        foreach (var name in new[] { CommandKey, @"shell\open", "shell" })
        {
            using var key = root.OpenSubKey(name);
            if (key == null) continue;
            if (key.ValueCount != 0 || key.SubKeyCount != 0) return;
            root.DeleteSubKey(name, false);
        }
        if (root.ValueCount == 0 && root.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(Key, false);
    }

    // Links from a browser may ONLY open the confirmation form. No network,
    // shell, profile changes or connect/disconnect commands on activation.
    internal static bool Valid(string input) =>
        input.Length <= MaxLength && input.StartsWith("veil://add/", StringComparison.OrdinalIgnoreCase) &&
        !input.Any(c => c is '"' or '\\' || char.IsControl(c) || char.IsWhiteSpace(c)) &&
        Encoding.UTF8.GetByteCount(input) <= MaxLength && ProfileImport.IsSubscription(input);

    internal static async Task Send(string name, string link)
    {
        if (!Valid(link)) throw new InvalidDataException();
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        using var timeout = new CancellationTokenSource(4500);
        await pipe.ConnectAsync(3500, timeout.Token).ConfigureAwait(false);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid)) throw new IOException();
        using var host = Process.GetProcessById(pid);
        if (!string.Equals(host.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        var data = Encoding.UTF8.GetBytes(link);
        await pipe.WriteAsync(BitConverter.GetBytes(data.Length), timeout.Token).ConfigureAwait(false);
        await pipe.WriteAsync(data, timeout.Token).ConfigureAwait(false);
        var ack = new byte[1];
        await pipe.ReadExactlyAsync(ack, timeout.Token).ConfigureAwait(false);
        if (ack[0] != 1) throw new IOException();
    }

    internal static async Task Listen(string name, Action<string> show, CancellationToken stop)
    {
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(3000);
                byte[] header = new byte[4];
                await server.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                if (BitConverter.ToInt32(header) is not (> 0 and <= MaxLength)) continue;
                byte[] data = new byte[BitConverter.ToInt32(header)];
                await server.ReadExactlyAsync(data, timeout.Token).ConfigureAwait(false);
                var input = new UTF8Encoding(false, true).GetString(data);
                if (!Valid(input)) continue;
                show(input);
                await server.WriteAsync(new byte[] { 1 }, timeout.Token).ConfigureAwait(false);
                // Disconnect invalidates unread bytes. Keep the acknowledgement available until the client closes.
                await server.ReadAsync(header, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ArgumentException) { }
            finally
            {
                try { server.Disconnect(); }
                catch (Exception e) when (e is IOException or InvalidOperationException) { }
            }
        }
    }

    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int id, int flags, nint first, nint second);
}

public partial class MainWindow
{
    CancellationTokenSource? links;

    internal async void SyncLinks()
    {
        if (preview || exiting) return;
        try
        {
            if (SubscriptionLinks.Registration != LinkRegistration.Ours) { links?.Cancel(); return; }
            if (links != null) return;
            using var lifetime = new CancellationTokenSource();
            links = lifetime;
            try
            {
                await SubscriptionLinks.Listen(SubscriptionLinks.PipeName,
                    link => Dispatcher.InvokeAsync(() => OfferLink(link)), lifetime.Token);
            }
            finally { links = null; }
        }
        catch { if (!exiting) Alert(SubscriptionLinks.Error); }
    }

    internal void OfferLink(string link)
    {
        if (exiting || preview || !SubscriptionLinks.Valid(link)) return;
        try
        {
            if (SubscriptionLinks.Registration != LinkRegistration.Ours) return;
            Restore();
            if (OwnedWindows.OfType<ImportWindow>().FirstOrDefault() is { } existing) { existing.Activate(); return; }
            Import(link);
        }
        catch { Alert(SubscriptionLinks.Error); }
    }
}
