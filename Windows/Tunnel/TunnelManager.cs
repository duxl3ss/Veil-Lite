using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Veil.Windows;

internal enum TunnelState { Missing, Repair, Running, OtherUser }

internal static class TunnelManager
{
    internal const string Name = "VeilLiteTunnel";
    internal const string SetupHint = "Установите службу Veil Lite в настройках «Туннель».";
    internal const string PipeName = "VeilLite.Tunnel.v1";
    internal const string Exe = "Veil.Tunnel.exe";
    const string Assembly = "Veil.Tunnel.dll";
    const string Runtime = "Veil.Tunnel.runtimeconfig.json";
    const string OwnerFile = "account.txt";
    const string Core = "veil-core.exe";
    const string Driver = "wintun.dll";
    internal static bool PackagePresent => new[] { Exe, Assembly, Core, Driver }
        .All(file => File.Exists(Path.Combine(AppContext.BaseDirectory, file)));
    const uint QueryStatus = 4;
    const uint QueryConfig = 1;
    const uint Stopped = 1, Running = 4;

    private static string Home
    {
        get
        {
            using var registry = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion");
            string path = registry?.GetValue("ProgramFilesDir") as string ?? throw new IOException();
            return Path.Combine(path, "Veil Lite Tunnel");
        }
    }
    private static string Command => $"\"{Path.Combine(Home, Exe)}\" --service";

    // Increment the helper revision only for a service change. Ordinary GUI
    // releases must not cause another installation prompt.
    private static string Version => $"{PipeName}:1:{CoreChild.CoreHash}:{CoreChild.DriverHash}";

    internal static SecurityIdentifier Account
    {
        get { using var identity = WindowsIdentity.GetCurrent(); return identity.User!; }
    }

    internal static bool Elevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    internal static SecurityIdentifier ReadOwner()
    {
        var lines = File.ReadAllLines(Path.Combine(Home, OwnerFile));
        if (lines.Length != 2 || lines[1] != Version) throw new InvalidDataException();
        return new SecurityIdentifier(lines[0]);
    }

    internal static TunnelState State
    {
        get
        {
            try
            {
                using var manager = Connect(false);
                using var service = OpenServiceW(manager, Name, QueryStatus | QueryConfig);
                if (service.IsInvalid && Marshal.GetLastWin32Error() == 1060)
                    return Directory.Exists(Home) ? TunnelState.Repair : TunnelState.Missing;
                CheckService(service);
                if (ReadOwner() != Account) return TunnelState.OtherUser;
                return Status(service).State == Running ? TunnelState.Running : TunnelState.Repair;
            }
            catch { return TunnelState.Repair; }
        }
    }

    // Do not hand subscriptions to a lookalike pipe, even one owned by the same account.
    internal static int ServerPid()
    {
        using var manager = Connect(false);
        using var service = OpenServiceW(manager, Name, QueryStatus | QueryConfig);
        CheckService(service);
        var status = Status(service);
        if (status.State != Running || status.ProcessId <= 0 || ReadOwner() != Account) throw new IOException();
        return status.ProcessId;
    }

    internal static async Task<bool> Manage(bool remove)
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Exe))
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = true, Verb = "runas",
            ArgumentList = { remove ? "--remove" : "--install", Account.Value }
        };
        try
        {
            using var installer = Process.Start(info) ?? throw new IOException();
            await installer.WaitForExitAsync();
            if (installer.ExitCode != 0) throw new IOException();
            return true;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { return false; }
    }

    // This entry point runs only in the separately confirmed installer. No caller
    // supplies file names, service commands, executable paths, or working folders.
    internal static void Install(SecurityIdentifier user, bool remove)
    {
        if (!Elevated || !user.IsAccountSid()) throw new UnauthorizedAccessException();
        using var serial = new Mutex(false, @"Global\VeilLite.Tunnel.Setup", out bool first);
        if (!first) throw new IOException();
        // Verify and lock the complete package before taking a running service offline.
        using var app = Open(Exe);
        using var dll = Open(Assembly);
        using var core = Open(Core, CoreChild.CoreHash);
        using var driver = Open(Driver, CoreChild.DriverHash);
        using var manager = Connect(true);
        var home = Home;
        if (Path.GetPathRoot(home)?.Length != 3 || new DriveInfo(home).DriveType != DriveType.Fixed)
            throw new IOException();
        var parent = Directory.GetParent(home) ?? throw new IOException();
        if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        if (Directory.Exists(home)) CheckDirectory(home);
        bool deleted = false;
        using (var old = OpenServiceW(manager, Name, QueryConfig | QueryStatus | 0x20 | 0x10000))
        {
            if (!old.IsInvalid)
            {
                CheckService(old);
                var previous = Status(old);
                if (previous.State != Stopped)
                {
                    if (previous.State != 3 && !ControlService(old, 1, out _) && Marshal.GetLastWin32Error() != 1062)
                        throw Error();
                    WaitFor(old, Stopped);
                }
                if (!DeleteService(old)) throw Error();
                deleted = true;
            }
            else if (Marshal.GetLastWin32Error() != 1060) throw Error();
        }

        if (deleted) WaitForRemoval(manager);
        if (Directory.Exists(home))
        {
            foreach (var file in new[] { Exe, Assembly, Runtime, OwnerFile, Core, Driver })
            {
                var path = Path.Combine(home, file);
                // SCM can report STOPPED before the apphost has unloaded its assemblies.
                for (int retry = 0; ; retry++)
                {
                    try { File.Delete(path); break; }
                    catch (IOException) when (retry < 30) { Thread.Sleep(100); }
                    catch (UnauthorizedAccessException) when (retry < 30) { Thread.Sleep(100); }
                }
            }
            Directory.Delete(home, recursive: false);
        }
        if (remove) return;

        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm("O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)");
        new DirectoryInfo(home).Create(security);
        CheckDirectory(home);
        Copy(app!, Exe);
        Copy(dll!, Assembly);
        Copy(core!, Core);
        Copy(driver!, Driver);
        File.WriteAllText(Path.Combine(home, Runtime),
            """{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}""");
        File.WriteAllLines(Path.Combine(home, OwnerFile), [user.Value, Version]);

        // SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START. The service idles until the owner connects.
        using var service = CreateServiceW(manager, Name, "Veil Lite Tunnel", 0x10 | QueryStatus | 0x10000,
            0x10, 2, 1, Command, null, 0, null, null, null);
        if (service.IsInvalid) throw Error();
        if (!StartServiceW(service, 0, 0)) throw Error();
        WaitFor(service, Running);

        FileStream? Open(string name, string? expected = null)
        {
            if (remove) return null;
            var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
            if (expected == null) return file;
            try
            {
                if (Convert.ToHexString(SHA256.HashData(file)) != expected) throw new InvalidDataException();
                file.Position = 0;
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        void Copy(FileStream source, string name)
        {
            using var target = new FileStream(Path.Combine(home, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            source.CopyTo(target);
        }
    }

    private static void CheckDirectory(string home)
    {
        var dir = new DirectoryInfo(home);
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException();
        var acl = dir.GetAccessControl();
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var owner = acl.GetOwner(typeof(SecurityIdentifier));
        if (!acl.AreAccessRulesProtected || (owner != admins && owner != system)) throw new UnauthorizedAccessException();
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.IdentityReference == admins || rule.IdentityReference == system) continue;
            if ((rule.FileSystemRights & ~(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize)) != 0)
                throw new UnauthorizedAccessException();
        }
        foreach (var entry in dir.EnumerateFileSystemInfos())
            if ((entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                entry.Name is not (Exe or Assembly or Runtime or OwnerFile or Core or Driver))
                throw new IOException();
    }

    private static Win32Exception Error() => new(Marshal.GetLastWin32Error());
    private static Handle Connect(bool install)
    {
        var manager = OpenSCManagerW(null, null, install ? 3u : 1u);
        if (manager.IsInvalid) throw Error();
        return manager;
    }

    static void CheckService(Handle service)
    {
        if (service.IsInvalid) throw Error();
        nint buffer = Marshal.AllocHGlobal(8192);
        try
        {
            if (!QueryServiceConfigW(service, buffer, 8192, out _)) throw Error();
            if (Marshal.ReadInt32(buffer) != 0x10 ||
                !string.Equals(Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, 16)), Command, StringComparison.OrdinalIgnoreCase))
                throw new IOException();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static ServiceStatus Status(Handle service)
    {
        if (!QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatus>(), out _)) throw Error();
        return status;
    }

    private static void WaitFor(Handle service, uint state)
    {
        var time = Stopwatch.StartNew();
        while (Status(service).State != state)
        {
            if (time.Elapsed.TotalSeconds > 25) throw new TimeoutException();
            Thread.Sleep(100);
        }
    }

    private static void WaitForRemoval(Handle manager)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            using var service = OpenServiceW(manager, Name, QueryStatus);
            if (service.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (error == 1060) return;
                if (error != 1072) throw new Win32Exception(error);
            }
            Thread.Sleep(100);
        }
        throw new TimeoutException();
    }

    private sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Handle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ServiceStatus
    {
        public uint Type, State, Accepted, Error, Specific, Checkpoint, Hint;
        public int ProcessId;
        public uint Flags;
    }

    const string Advapi = "advapi32.dll";
    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Handle OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Handle OpenServiceW(Handle manager, string name, uint access);
    [DllImport(Advapi, SetLastError = true)]
    static extern bool QueryServiceStatusEx(Handle service, int level, out ServiceStatus status, int size, out int needed);
    [DllImport(Advapi, ExactSpelling = true, SetLastError = true)]
    static extern bool QueryServiceConfigW(Handle service, nint config, int bytes, out int needed);
    [DllImport(Advapi, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern Handle CreateServiceW(Handle manager, string name, string title, uint access, uint type, uint start,
        uint error, string command, string? group, nint id, string? dependencies, string? account, string? password);
    [DllImport(Advapi, ExactSpelling = true, SetLastError = true)]
    static extern bool StartServiceW(Handle service, int count, nint args);
    [DllImport(Advapi, SetLastError = true)]
    static extern bool ControlService(Handle service, int command, out ServiceStatus status);
    [DllImport(Advapi, SetLastError = true)]
    static extern bool DeleteService(Handle service);
    [DllImport(Advapi)]
    static extern bool CloseServiceHandle(nint handle);
}
