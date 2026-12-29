using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace Veil.Windows;

internal interface ISystemProxy
{
    void Apply(int port);
    void Restore();
}

internal sealed record ProxyState(int Flags, string Server, string Bypass);

/// WinINet applies these options to the interactive user's default connection.
/// Journal before switching, including previously enabled automatic/PAC flags.
internal sealed class WinInetProxy : ISystemProxy
{
    private const string RecoveryKey = @"Software\VeilLite\Windows";
    private const string RecoveryValue = "PreviousSystemProxy";
    private sealed record Journal(ProxyState Before, ProxyState Applied);

    public void Apply(int port)
    {
        Restore();
        var applied = new ProxyState(3, $"127.0.0.1:{port}", "localhost;127.*;[::1]");
        var journal = new Journal(Read(), applied);
        using var key = Registry.CurrentUser.CreateSubKey(RecoveryKey);
        key.SetValue(RecoveryValue, JsonSerializer.Serialize(journal), RegistryValueKind.String);
        key.Flush();
        Write(applied);
        if (Read() != applied) throw new InvalidOperationException("Системный прокси не применён.");
    }

    public void Restore()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RecoveryKey, true);
        if (key?.GetValue(RecoveryValue) is not string saved) return;
        var journal = JsonSerializer.Deserialize<Journal>(saved) ?? throw new InvalidDataException();
        var current = Read();
        var restore = Restoration(current, journal.Before, journal.Applied);
        if (restore != current)
        {
            Write(restore);
            if (Read() != restore) throw new IOException("Системный прокси не восстановлен.");
        }
        key.DeleteValue(RecoveryValue);
    }

    // Do not undo another app's configuration or a manual change while connected.
    internal static ProxyState Restoration(ProxyState current, ProxyState before, ProxyState applied) =>
        current.Server != applied.Server ? current : new(
            current.Flags == applied.Flags ? before.Flags : current.Flags,
            before.Server, current.Bypass == applied.Bypass ? before.Bypass : current.Bypass);

    private const int PerConnectionOption = 75, SettingsChanged = 39, Refresh = 37;
    private const int Flags = 1, ProxyServer = 2, ProxyBypass = 3, FlagsUi = 10;

    [StructLayout(LayoutKind.Sequential)]
    private struct Option
    {
        public int Id;
        public nint Value; // x64 union: DWORD, FILETIME or LPWSTR
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList
    {
        public int Size;
        public nint Connection;
        public int Count;
        public int Error;
        public nint Options;
    }

    [DllImport("wininet.dll", ExactSpelling = true)]
    private static extern bool InternetQueryOptionW(nint handle, int option, ref OptionList list, ref int length);
    [DllImport("wininet.dll", ExactSpelling = true)]
    private static extern bool InternetSetOptionW(nint handle, int option, ref OptionList list, int length);
    [DllImport("wininet.dll", ExactSpelling = true, EntryPoint = "InternetSetOptionW")]
    private static extern bool Notify(nint handle, int option, nint data, int length);
    [DllImport("kernel32.dll")]
    private static extern nint GlobalFree(nint memory);

    private static OptionList List(GCHandle pin) => new()
    {
        Size = Marshal.SizeOf<OptionList>(),
        Count = 3,
        Options = pin.AddrOfPinnedObject()
    };

    private static ProxyState Read()
    {
        var items = new Option[] { new() { Id = FlagsUi }, new() { Id = ProxyServer }, new() { Id = ProxyBypass } };
        var pin = GCHandle.Alloc(items, GCHandleType.Pinned);
        try
        {
            var list = List(pin);
            int size = list.Size;
            if (!InternetQueryOptionW(0, PerConnectionOption, ref list, ref size)) throw new IOException();
            return new((int)items[0].Value, Marshal.PtrToStringUni(items[1].Value) ?? "",
                Marshal.PtrToStringUni(items[2].Value) ?? "");
        }
        finally
        {
            pin.Free();
            GlobalFree(items[1].Value);
            GlobalFree(items[2].Value);
        }
    }

    private static void Write(ProxyState value)
    {
        var items = new Option[] { new() { Id = Flags, Value = value.Flags },
            new() { Id = ProxyServer }, new() { Id = ProxyBypass } };
        var pin = GCHandle.Alloc(items, GCHandleType.Pinned);
        try
        {
            items[1].Value = Marshal.StringToHGlobalUni(value.Server);
            items[2].Value = Marshal.StringToHGlobalUni(value.Bypass);
            var list = List(pin);
            if (!InternetSetOptionW(0, PerConnectionOption, ref list, list.Size) ||
                !Notify(0, SettingsChanged, 0, 0) || !Notify(0, Refresh, 0, 0)) throw new IOException();
        }
        finally
        {
            pin.Free();
            Marshal.FreeHGlobal(items[1].Value);
            Marshal.FreeHGlobal(items[2].Value);
        }
    }
}
