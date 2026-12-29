using System.Net;
using System.Net.Sockets;

namespace Veil.Windows.Tests;

public static class EngineTests
{
    private sealed class LocalProxy : ISystemProxy
    {
        public int? Port;
        public bool Reject;
        public void Apply(int port)
        {
            Port = port;
            if (Reject) throw new IOException("private data");
        }
        public void Restore() => Port = null;
    }

    private static void Check(bool success, string test)
    {
        if (!success) throw new Exception(test);
    }

    private static async Task CheckForwarding(int proxyPort, TcpListener selected, CancellationToken token)
    {
        async Task<byte[]> Read(NetworkStream stream, int length)
        {
            var bytes = new byte[length];
            await stream.ReadExactlyAsync(bytes, token);
            return bytes;
        }

        using var destination = new TcpListener(IPAddress.Loopback, 0);
        destination.Start();
        int port = ((IPEndPoint)destination.LocalEndpoint).Port;
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, proxyPort, token);
        var local = client.GetStream();
        byte[] greeting = [5, 1, 0], noAuth = [5, 0];
        await local.WriteAsync(greeting, token);
        Check((await Read(local, 2)).SequenceEqual(noAuth), "Loopback SOCKS5 handshake");
        // Literal loopback destinations bypass the selector. The stub maps TEST-NET-1 to the local peer.
        byte[] connect = [5, 1, 0, 1, 192, 0, 2, 1, (byte)(port >> 8), (byte)port];
        await local.WriteAsync(connect, token);
        await local.WriteAsync("ping"u8.ToArray(), token);

        // Only the newly selected server may establish the connection to the TCP peer.
        using var relay = await selected.AcceptTcpClientAsync(token);
        var upstream = relay.GetStream();
        Check((await Read(upstream, 3)).SequenceEqual(greeting), "Selected server received SOCKS5 greeting");
        await upstream.WriteAsync(noAuth, token);
        Check((await Read(upstream, connect.Length)).SequenceEqual(connect), "SOCKS5 CONNECT to local peer");
        using var outbound = new TcpClient();
        await outbound.ConnectAsync(IPAddress.Loopback, port, token);
        using var peer = await destination.AcceptTcpClientAsync(token);
        await upstream.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, token);
        Check((await Read(local, 10))[1] == 0, "SOCKS5 CONNECT succeeded");
        await outbound.GetStream().WriteAsync(await Read(upstream, 4), token);
        Check((await Read(peer.GetStream(), 4)).AsSpan().SequenceEqual("ping"u8), "TCP request through veil-core");
        await peer.GetStream().WriteAsync("pong"u8.ToArray(), token);
        await upstream.WriteAsync(await Read(outbound.GetStream(), 4), token);
        Check((await Read(local, 4)).AsSpan().SequenceEqual("pong"u8), "TCP reply through veil-core");
    }

    public static async Task Run()
    {
        var before = new ProxyState(13, "previous", "exceptions");
        var applied = new ProxyState(3, "127.0.0.1:12345", "localhost");
        Check(WinInetProxy.Restoration(applied, before, applied) == before, "Restore PAC flags and old values");
        var manual = applied with { Server = "another" };
        Check(WinInetProxy.Restoration(manual, before, applied) == manual, "Keep other proxy's settings");

        // Synthetic local SOCKS endpoints. Never enable TUN or write Windows proxy settings.
        var fake = new LocalProxy();
        var engine = new VpnEngine(fake);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var selected = new TcpListener(IPAddress.Loopback, 0);
        selected.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int selectedPort = ((IPEndPoint)selected.LocalEndpoint).Port;
        var a = new Server("a", "One", "", "SOCKS", $"socks://127.0.0.1:{port}#One");
        var b = new Server("b", "Two", "", "SOCKS", $"socks://127.0.0.1:{selectedPort}#Two");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        var token = deadline.Token;
        try
        {
            await engine.RecoverAsync();
            try
            {
                await engine.PingAsync(a, new CancellationToken(true));
                throw new Exception("Pre-cancelled measurement ran");
            }
            catch (OperationCanceledException) { }
            Check(await engine.PingAsync(a, token) is >= 0, "Loopback TCP probe");
            var timing = System.Diagnostics.Stopwatch.StartNew();
            await engine.ConnectAsync([a, b], a, false, token);
            long ready = timing.ElapsedMilliseconds;
            int? pid = engine.ProcessId;
            Check(pid != null && fake.Port > 0 && fake.Port == engine.ActivePort, "Mixed listener");
            timing.Restart();
            await engine.ConnectAsync([a, b], b, false, token);
            Console.WriteLine($"Local core ready {ready} ms, selector switch {timing.ElapsedMilliseconds} ms");
            Check(pid == engine.ProcessId, "Hot switch without restart");
            await CheckForwarding(fake.Port!.Value, selected, token);
            engine.Entry = a;
            try
            {
                await engine.ConnectAsync([a, b], a, false, token);
                throw new Exception("Invalid chain was accepted");
            }
            catch (EngineFailure)
            {
                Check(pid == engine.ProcessId && fake.Port == engine.ActivePort && fake.Port > 0,
                    "Invalid chain leaves existing connection intact");
            }
            await engine.DisconnectAsync();
            Check(fake.Port == null && engine.ProcessId == null, "Disconnect restores proxy");
            await engine.ConnectAsync([a, b], b, false, token);
            Check(engine.ActivePort != null, "Relay chain");
            await engine.DisconnectAsync();

            fake.Reject = true;
            try
            {
                await engine.ConnectAsync([a, b], b, false, token);
                throw new Exception("Proxy rejection was ignored");
            }
            catch (EngineFailure ex)
            {
                Check(!ex.Message.Contains("private data"), "Error text is sanitized");
                Check(fake.Port == null && engine.ProcessId == null, "Failed start rolls back");
            }
        }
        finally { await engine.DisconnectAsync(); }
    }
}
