using System.Diagnostics.Tracing;

namespace Veil.Windows.Tests;

// Observe .NET events in-process. Never capture URLs, headers, payloads or addresses.
internal sealed class WindowNetworkAudit : EventListener
{
    private int attempts;

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name is "System.Net.Http" or "System.Net.Sockets" or "System.Net.NameResolution")
            EnableEvents(source, EventLevel.Informational);
    }

    protected override void OnEventWritten(EventWrittenEventArgs args)
    {
        if (args.EventName is "RequestStart" or "ConnectStart" or "ResolutionStart")
            Interlocked.Increment(ref attempts);
    }

    internal void AssertQuiet()
    {
        if (Volatile.Read(ref attempts) != 0)
            throw new Exception("Unexpected network activity while exercising the offline UI");
    }
}
