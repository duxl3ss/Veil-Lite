using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Veil.Windows;

internal static class TunnelProgram
{
    static readonly CancellationTokenSource Shutdown = new();
    static readonly ServiceMainCallback MainCallback = RunService;
    static readonly HandlerCallback Handler = Control;
    static nint registration;

    static int Main(string[] args)
    {
        try
        {
            if (args is ["--service"])
            {
                var table = new Entry[] { new() { Name = TunnelManager.Name,
                    Main = Marshal.GetFunctionPointerForDelegate(MainCallback) }, new() };
                return StartServiceCtrlDispatcherW(table) ? 0 : 1;
            }
            if (args is ["--install" or "--remove", var sid])
            {
                TunnelManager.Install(new SecurityIdentifier(sid), args[0] == "--remove");
                return 0;
            }
        }
        catch { return 1; }
        return 2;
    }

    private static void RunService(int count, nint args)
    {
        registration = RegisterServiceCtrlHandlerExW(TunnelManager.Name, Handler, 0);
        if (registration == 0) return;
        try
        {
            Publish(2);
            var user = TunnelManager.ReadOwner();
            TunnelServer.Listen(user, () => Publish(4), Shutdown.Token).GetAwaiter().GetResult();
            Publish(1);
        }
        catch { Publish(1, 1064); }
    }

    private static uint Control(uint command, uint type, nint data, nint context)
    {
        if (command is 1 or 5) // STOP, SHUTDOWN
        {
            Publish(3);
            Shutdown.Cancel();
        }
        return 0;
    }

    private static void Publish(uint state, uint error = 0)
    {
        var status = new TunnelManager.ServiceStatus { Type = 0x10, State = state, Error = error,
            Accepted = state == 4 ? 5u : 0u, Hint = state is 2 or 3 ? 23000u : 0u };
        SetServiceStatus(registration, ref status);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry { public string? Name; public nint Main; }
    delegate void ServiceMainCallback(int count, nint args);
    delegate uint HandlerCallback(uint command, uint type, nint data, nint context);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern bool StartServiceCtrlDispatcherW([In] Entry[] table);
    [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint RegisterServiceCtrlHandlerExW(string name, HandlerCallback handler, nint context);
    [DllImport("advapi32.dll")]
    private static extern bool SetServiceStatus(nint handle, ref TunnelManager.ServiceStatus status);
}
