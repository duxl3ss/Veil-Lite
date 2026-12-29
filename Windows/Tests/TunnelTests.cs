using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Veil.Windows.Tests;

internal static class TunnelTests
{
    sealed class LocalAdapter : ISystemProxy
    {
        public int Current;
        public void Apply(int port) => Current = port;
        public void Restore() => Current = 0;
    }

    static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
    }

    public static async Task Run()
    {
        var tunnel = new TunnelPreferences();
        Check(tunnel.Validate(1280) == null && tunnel.Validate(1501) != null, "TUN MTU range");
        Check((tunnel with { HttpPort = 1023 }).Validate(1500) != null &&
            (tunnel with { SocksPort = tunnel.HttpPort }).Validate(1500) != null, "Port validation");
        Check(TunnelPreferences.ValidPeer("wss://[::1]:443/") && !TunnelPreferences.ValidPeer("ws://localhost")
            && !TunnelPreferences.ValidPeer("file://localhost:5000"), "Yggdrasil peer validation");
        var mesh = tunnel with { Yggdrasil = true, Peers = "tls://127.0.0.1:1234" };
        Check(mesh.Validate(1500) == null && (mesh with { Password = new string('я', 33) }).Validate(1500) != null,
            "Mesh password limit is in bytes");
        var exit = new Server("exit", "Relay", "", "SOCKS", "socks://[201::123]:1234");
        var entry = new Server("entry", "Entry", "", "SOCKS", "socks://127.0.0.1:1234");
        var chain = VpnEngine.Profile(exit, entry, mesh, false)["outbounds"]!.AsArray();
        Check(chain[0]!["streamSettings"]!["sockopt"]!["dialerProxy"]!.ToString() == "veil-mesh"
              && chain[1]!["streamSettings"]!["sockopt"]!["dialerProxy"]!.ToString() == "veil-entry"
              && chain[2]!["tag"]!.ToString() == "veil-entry", "Mesh chain");
        // Two independent mixed listeners, isolated from the system proxy.
        using var socks = new TcpListener(IPAddress.Loopback, 0);
        using var http = new TcpListener(IPAddress.Loopback, 0);
        using var upstream = new TcpListener(IPAddress.Loopback, 0);
        socks.Start(); http.Start(); upstream.Start();
        static int Port(TcpListener item) => ((IPEndPoint)item.LocalEndpoint).Port;
        var local = entry with { Profile = $"socks://127.0.0.1:{Port(upstream)}#Entry" };
        var second = local with { Id = "secondary" };
        var lib = new Library { Sources = [new Source("a", "Test", [local, second])] };
        lib.Tunnel.SocksPort = Port(socks);
        lib.Tunnel.HttpPort = Port(http);
        lib.Routing.Rules.Add(new RouteRule { Target = "srv-secondary", Domains = ["example.invalid"] });
        var adapter = new LocalAdapter();
        var engine = new VpnEngine(adapter);
        engine.Configure(lib);
        socks.Stop(); http.Stop();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(24));
        var token = deadline.Token;
        try
        {
            Check(await engine.PingAsync(local, token) is >= 0 && engine.ProcessId == null, "Manual TCP probe uses no subprocess");
            using (var probe = await upstream.AcceptTcpClientAsync(token))
                Check(await probe.GetStream().ReadAsync(new byte[8], token) == 0, "TCP probe sends no payload");
            foreach (var profile in new[]
            {
                $"hy2://sample@127.0.0.1:{Port(upstream)}",
                "tuic://sample:secret@127.0.0.1:443", "wg://key@127.0.0.1:51820?publickey=sample",
                "vless://sample@127.0.0.1:443?type=kcp",
                """{"outbounds":[{"type":"hysteria2","server":"127.0.0.1","server_port":443}]}"""
            })
            {
                var sample = await engine.MeasureLatencyAsync(local with { Profile = profile }, token);
                Check(sample.Mode == PingMode.Icmp && sample.Milliseconds >= 0 && !upstream.Pending(),
                    "Datagram profiles measure loopback latency without a TCP connection");
            }
            await engine.ConnectAsync(lib.All.ToList(), local, false, token);
            Check(adapter.Current == lib.Tunnel.HttpPort, "WinINet receives configured HTTP port");
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, lib.Tunnel.SocksPort, token);
            await client.GetStream().WriteAsync(new byte[] { 5, 1, 0 }, token);
            var reply = new byte[2];
            await client.GetStream().ReadExactlyAsync(reply, token);
            Check(reply[0] == 5 && reply[1] == 0, "SOCKS5 listener responds on configured port");
            int? first = engine.ProcessId;
            lib.Mtu = 1440;
            engine.Configure(lib);
            await engine.ConnectAsync(lib.All.ToList(), local, false, token);
            Check(first != engine.ProcessId, "New settings require a new core session");
            int? beforeRus = engine.ProcessId;
            lib.Routing.RusDirect = true;
            engine.Configure(lib);
            await engine.ConnectAsync(lib.All.ToList(), local, false, token);
            int? withRus = engine.ProcessId;
            Check(withRus != null && withRus != beforeRus, "Enabling RUS applies a fresh route plan");
            await engine.ConnectAsync(lib.All.ToList(), second, false, token);
            Check(engine.ProcessId == withRus, "RUS keeps hot switching with a named outbound");
            lib.Routing.RusDirect = false;
            engine.Configure(lib);
            await engine.ConnectAsync(lib.All.ToList(), second, false, token);
            Check(engine.ProcessId != withRus && adapter.Current == lib.Tunnel.HttpPort, "Disabling RUS rebuilds the route plan");
        }
        finally { await engine.DisconnectAsync(); }
        Check(adapter.Current == 0, "Disconnected test adapter");
    }
}
