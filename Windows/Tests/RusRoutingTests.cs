using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows.Tests;

internal static class RusRoutingTests
{
    static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException($"RUS: {scenario}");
    }

    internal static async Task Run()
    {
        var lib = new Library { Routing = new() { Preset = "global" } };
        var original = Preferences.Edit(lib);
        Check(!lib.Routing.RusDirect && !RoutingConfig.Ordered(lib.Routing).Any(), "opt-in only");
        lib.Routing.RusDirect = true;
        Check(Preferences.NetworkChanged(lib, original), "reconnect on change");
        var saved = JsonSerializer.Serialize(lib);
        Check(saved.Length < 10000 && !saved.Contains("77.88.8.0") &&
            JsonSerializer.Deserialize<Library>(saved)!.Routing.RusDirect, "persist flag without data");
        Check(!lib.Routing.UsesGeo, "offline when GeoSite is absent");

        var rules = RoutingConfig.Ordered(lib.Routing).ToArray();
        Check(rules is [{ Target: "direct", IPs.Length: 0 }, { Target: "direct", Domains.Length: 0, Port: "1-65535" }],
            "separate domain and port-constrained IP rules");
        var domains = rules[0].Domains.ToHashSet(StringComparer.Ordinal);
        Check(domains.IsSupersetOf(["ru", "xn--p1ai", "xn--p1acf", "moscow", "xn--80adxhks",
            "vk.com", "ozonusercontent.com", "yandex.net", "userapi.com", "wbstatic.net",
            "sberbank.com", "vtb.com", "moex.com", "okko.tv", "habr.com", "full:1018213540.rsc.cdn77.org"]), "key service coverage");
        Check(domains.Count == rules[0].Domains.Length && !domains.Overlaps(
            ["com", "org", "net", "cloudflare.com", "ubs.com", "github.com", "cdn77.org", "google.com", "gosuslugi.ru"]),
            "compact suffixes without unrelated registries or CDNs");
        var nets = rules[1].IPs.Select(IPNetwork.Parse).ToArray();
        Check(nets.Length >= 20000 && nets.All(n => n.PrefixLength > 0) &&
            nets.Any(n => n.Contains(IPAddress.Parse("77.88.8.8"))) &&
            nets.Any(n => n.Contains(IPAddress.Parse("2a02:6b8::feed:ff"))) &&
            !nets.Any(n => n.Contains(IPAddress.Parse("192.0.2.1")) || n.Contains(IPAddress.Parse("2001:db8::1"))),
            "IPv4 and IPv6 coverage");
        var manual = new RouteRule { Domains = ["domain:exception.ru"], Target = "proxy" };
        lib.Routing.Rules.Add(manual);
        Check(RoutingConfig.Ordered(lib.Routing).First() == manual, "manual priority");
        lib.Routing.Rules.Clear();

        using var viaRus = Listen();
        using var viaProxy = Listen();
        using var mixed = Listen();
        var server = new Server("local", "Test", "", "SOCKS", $"socks://127.0.0.1:{Port(viaProxy)}");
        Check(VpnEngine.ConnectionProfile(server, null, null, false, false) is JsonArray, "unchanged native format");
        var profile = VpnEngine.ConnectionProfile(server, null, null, false, true).AsObject();
        Check((string?)profile["routing"]?["domainStrategy"] == "IPOnDemand" &&
            profile["outbounds"]!.AsArray().Any(o => (string?)o?["protocol"] == "freedom"), "standalone direct path");
        var named = server with { Profile = """{"outbounds":[{"protocol":"socks","tag":"direct"}],"routing":{"balancers":[]}}""" };
        var full = VpnEngine.ConnectionProfile(named, null, null, false, true);
        Check(full["routing"]?["balancers"] == null && (string?)full["outbounds"]?[0]?["tag"] == "proxy" &&
            (string?)full["outbounds"]?[1]?["protocol"] == "freedom", "only local routes may bypass the proxy");
        var options = new JsonObject();
        var config = new JsonObject
        {
            ["options"] = options, ["tun"] = new JsonObject { ["enabled"] = true, ["mtu"] = 1500, ["ipv4_only"] = false },
            ["profiles"] = new JsonObject { [server.Id] = profile }, ["active"] = server.Id,
            ["http_port"] = Port(mixed), ["socks_port"] = 0, ["log_level"] = "none",
            ["control"] = new JsonObject { ["listen"] = "127.0.0.1:19871", ["secret"] = new string('b', 64) }
        };
        RoutingConfig.Apply(options, config, lib);
        var encoded = JsonSerializer.SerializeToUtf8Bytes(config);
        Check(encoded.Length < TunnelServer.Limit && TunnelServer.Validate(encoded)["geo_dir"] == null, "TUN wire format");
        Check(options["routingRules"]!.AsArray().All(r => (string?)r?["outboundTag"] == "direct"), "direct targets");

        // Run the real core. Replace only the direct *destination* with a second
        // loopback SOCKS listener. No connection is made to any of the test names
        // or addresses. DNS hosts are local fixtures, never public lookups.
        config.Remove("control");
        config["tun"]!["enabled"] = false;
        await using var resolver = new LocalDns();
        options["dns"] = new JsonArray(resolver.Address);
        // If a server-supplied override slipped through, this would use the wrong route.
        profile["dns"] = new JsonObject { ["hosts"] = new JsonObject { ["rus.invalid"] = "192.0.2.1" } };
        var alternate = server with { Profile = $"socks://127.0.0.1:{Port(viaRus)}" };
        profile["outbounds"]!.AsArray().Add(OutboundCodec.Parse(alternate, "test-rus"));
        foreach (var r in options["routingRules"]!.AsArray()) r!["outboundTag"] = "test-rus";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        int port = Port(mixed);
        mixed.Stop();
        var token = timeout.Token;
        await using var core = await CoreChild.Start(JsonSerializer.SerializeToUtf8Bytes(config), false, token);
        foreach (var host in new[] { "gosuslugi.ru", "lk.nalog.ru", "tickets.rzd.ru", "site.xn--p1ai", "cdn.ozonusercontent.com",
            "news.vk.com", "1018213540.rsc.cdn77.org", "77.88.8.8", "2a02:6b8::feed:ff", "rus.invalid" })
            await AssertRoute(host, viaRus);
        foreach (var host in new[] { "192.0.2.1", "2001:db8::1", "vk.com.invalid", "notru.invalid", "other.invalid",
            "other.rsc.cdn77.org" })
            await AssertRoute(host, viaProxy);

        // Verify the real freedom transport independently. A synthetic name maps
        // to loopback in the local resolver. A final block excludes the built-in LAN
        // fallback, so only the RUS rule can deliver the request to the peer.
        using var target = Listen();
        using var directListener = Listen();
        int directPort = Port(directListener);
        directListener.Stop();
        config["http_port"] = directPort;
        const string testName = "local.rus-direct.invalid";
        var directRules = options["routingRules"]!.AsArray();
        foreach (var r in directRules) r!["outboundTag"] = "direct";
        directRules[0]!["domain"]!.AsArray().Add("full:" + testName);
        directRules.Add(new JsonObject { ["network"] = "tcp,udp", ["outboundTag"] = "block" });
        await using var directCore = await CoreChild.Start(JsonSerializer.SerializeToUtf8Bytes(config), false, token);
        using (var local = await Connect(directCore, directPort))
        {
            var input = local.GetStream();
            await input.WriteAsync(new byte[] { 5, 1, 0 }, token);
            await input.ReadExactlyAsync(new byte[2], token);
            byte[] request = [5, 1, 0, 3, (byte)testName.Length, .. Encoding.ASCII.GetBytes(testName),
                (byte)(Port(target) >> 8), (byte)Port(target)];
            await input.WriteAsync(request, token);
            await input.WriteAsync("veil"u8.ToArray(), token);
            using var peer = await target.AcceptTcpClientAsync(token);
            var bytes = new byte[4];
            await peer.GetStream().ReadExactlyAsync(bytes, token);
            Check(bytes.SequenceEqual("veil"u8.ToArray()) && !viaProxy.Pending() && !viaRus.Pending(),
                "direct connection with no upstream SOCKS traffic");
        }

        async Task<TcpClient> Connect(CoreChild child, int listenPort)
        {
            while (true)
            {
                Check(!child.HasExited, "core rejected test fixture");
                var client = new TcpClient();
                try { await client.ConnectAsync(IPAddress.Loopback, listenPort, token); return client; }
                catch (SocketException) { client.Dispose(); await Task.Delay(60, token); }
                catch { client.Dispose(); throw; }
            }
        }

        async Task AssertRoute(string host, TcpListener expected)
        {
            using var client = await Connect(core, port);
            var input = client.GetStream();
            await input.WriteAsync(new byte[] { 5, 1, 0 }, token);
            await input.ReadExactlyAsync(new byte[2], token);
            var dest = IPAddress.TryParse(host, out var address) ? address.GetAddressBytes() : Encoding.ASCII.GetBytes(host);
            byte[] request = address == null
                ? [5, 1, 0, 3, (byte)dest.Length, .. dest, 1, 187]
                : [5, 1, 0, (byte)(dest.Length == 4 ? 1 : 4), .. dest, 1, 187];
            await input.WriteAsync(request, token);
            await input.WriteAsync("test"u8.ToArray(), token);
            while (!viaProxy.Pending() && !viaRus.Pending())
            {
                if (token.IsCancellationRequested) throw new TimeoutException("RUS: no route for " + host);
                await Task.Delay(10);
            }
            Check(expected.Pending(), $"unexpected route for {host}");
            using var stub = await expected.AcceptTcpClientAsync(token);
            await stub.GetStream().ReadExactlyAsync(new byte[3], token);
        }
    }


    // Exercise the real DNS path. Profile-level hosts and resolvers must be ignored.
    sealed class LocalDns : IAsyncDisposable
    {
        readonly UdpClient socket = new(new IPEndPoint(IPAddress.Loopback, 0));
        readonly CancellationTokenSource stop = new();
        readonly Task server;
        public string Address => $"udp+local://{socket.Client.LocalEndPoint}";
        public LocalDns() => server = Respond();

        async Task Respond()
        {
            var token = stop.Token;
            while (true)
            {
                var datagram = await socket.ReceiveAsync(token);
                var query = datagram.Buffer;
                int at = 12;
                var labels = new List<string>();
                while (query[at] != 0)
                {
                    var n = query[at++];
                    labels.Add(Encoding.ASCII.GetString(query, at, n));
                    at += n;
                }
                string host = string.Join('.', labels).ToLowerInvariant();
                bool ipv4 = query[at + 1] == 0 && query[at + 2] == 1;
                byte[] ip = host switch
                {
                    "rus.invalid" => [77, 88, 8, 8],
                    "local.rus-direct.invalid" => [127, 0, 0, 1],
                    _ => [192, 0, 2, 1]
                };
                byte[] reply = [query[0], query[1], 0x81, 0x80, 0, 1, 0, (byte)(ipv4 ? 1 : 0), 0, 0, 0, 0,
                    .. query[12..(at + 5)]];
                if (ipv4) reply = [.. reply, 0xc0, 12, 0, 1, 0, 1, 0, 0, 0, 30, 0, 4, .. ip];
                await socket.SendAsync(reply, datagram.RemoteEndPoint, token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            stop.Cancel();
            try { await server; }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            finally { socket.Dispose(); stop.Dispose(); }
        }
    }

    static TcpListener Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;
}
