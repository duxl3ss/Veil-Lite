using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Veil.Windows;

internal sealed class EngineFailure(string message) : InvalidOperationException(message);

internal interface ICoreSession : IAsyncDisposable
{
    int Id { get; }
    Task Exited { get; }
    bool HasExited => Exited.IsCompleted;
}

/// Starts the pinned executable in a kill-on-close job. Profiles and control
/// secrets cross a user-only pipe (the core reads -c via read_to_string).
internal sealed partial class CoreChild : ICoreSession
{
    public int Id => Process.Id;
    public Task Exited => Process.WaitForExitAsync();
    public bool HasExited => Process.HasExited;
    internal const string DriverHash = "E5DA8447DC2C320EDC0FC52FA01885C103DE8C118481F683643CACC3220DAFCE";

    private readonly SafeFileHandle job;
    private readonly FileStream? driver;
    private readonly bool tun;
    internal Process Process { get; }

    private static FileStream Verified(string fileName, string hash)
    {
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        if (!File.Exists(path)) throw new EngineFailure("Файлы Veil Core отсутствуют. Выполните Tools/Build.ps1 и пересоберите приложение.");
        var file = File.OpenRead(path);
        try
        {
            if (Convert.ToHexString(SHA256.HashData(file)) != hash)
                throw new EngineFailure("Не удалось проверить целостность Veil Core или Wintun.");
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private CoreChild(string pipe, bool useTun)
    {
        using var exe = Verified("veil-core.exe", CoreHash);
        tun = useTun;
        job = CreateJobObjectW(0, null);
        Process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe.Name,
                WorkingDirectory = AppContext.BaseDirectory,
                ArgumentList = { "run", "-c", @"\\.\pipe\" + pipe },
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                // TUN needs a private console to receive CTRL_C_EVENT on disconnect.
                CreateNoWindow = !tun,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        bool started = false;
        try
        {
            if (tun) driver = Verified("wintun.dll", DriverHash);
            var limits = new JobLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<JobLimits>()))
                throw new IOException();
            started = Process.Start();
            if (!started || !AssignProcessToJobObject(job, Process.SafeHandle)) throw new IOException();
            // The core may include private URLs and protocol errors in diagnostic output.
            _ = Process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            _ = Process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
        }
        catch
        {
            if (started && !Process.HasExited) Process.Kill();
            Process.Dispose();
            driver?.Dispose();
            job.Dispose();
            throw;
        }
    }

    internal static async Task<CoreChild> Start(byte[] payload, bool tun, CancellationToken token)
    {
        var name = $"veil-{Guid.NewGuid():N}";
        using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        token.ThrowIfCancellationRequested();
        var child = new CoreChild(name, tun);
        try
        {
            await pipe.WaitForConnectionAsync(token);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid) || pid != child.Process.Id)
                throw new IOException();
            await pipe.WriteAsync(payload, token);
            return child;
        }
        catch
        {
            await child.DisposeAsync();
            throw;
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (tun && !Process.HasExited && AttachConsole(Process.Id))
            {
                // Only signal a console shared exclusively with this one child.
                bool ignored = false;
                try
                {
                    var clients = new int[2];
                    if (GetConsoleProcessList(clients, 2) == 2 && clients.Contains(Process.Id))
                    {
                        ignored = SetConsoleCtrlHandler(0, true);
                        if (ignored && GenerateConsoleCtrlEvent(0, 0))
                            await Task.Run(() => Process.WaitForExit(15000));
                    }
                }
                finally
                {
                    if (ignored) SetConsoleCtrlHandler(0, false);
                    FreeConsole();
                }
            }
        }
        finally
        {
            bool forcedTunnelStop = tun && !Process.HasExited;
            job.Dispose();
            await Process.WaitForExitAsync();
            Process.Dispose();
            driver?.Dispose();
            if (forcedTunnelStop)
                throw new EngineFailure("Туннель остановлен принудительно. Проверьте DNS и повторно включите и отключите TUN.");
        }
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION layout for Windows x64.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    private struct JobLimits { [FieldOffset(16)] public uint Flags; }
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int type, ref JobLimits limits, int bytes);
    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();
    [DllImport("kernel32.dll")]
    private static extern uint GetConsoleProcessList([Out] int[] ids, uint count);
    [DllImport("kernel32.dll")]
    private static extern bool GenerateConsoleCtrlEvent(int signal, int group);
    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleCtrlHandler(nint handler, bool ignore);
}
