using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows;

public sealed partial class VpnEngine
{
    private Library? library;
    private TunnelPreferences? tunnel;
    private PingMode pingMode;

    internal void Configure(Library lib)
    {
        library = lib;
        Entry = lib.Find(lib.Entry);
        tunnel = lib.Tunnel with { };
        Mtu = lib.Mtu;
        Ipv4Only = lib.Ipv4Only;
        pingMode = lib.PingMode;
    }

    // Snapshot the server lists on the UI thread, then resolve route files and
    // build the options on the worker. No accounts or access URLs are needed.
    private Library CapturePlan()
    {
        var sources = library?.Sources.Select(source => new Source(source.Id, source.Name, [.. source.Servers])).ToList()
            ?? [];
        if (Entry != null && sources.All(s => s.Servers.All(item => item.Id != Entry.Id)))
            sources.Add(new Source("entry", "", [Entry]));
        return new Library
        {
            Sources = sources,
            Entry = Entry?.Id,
            General = new GeneralSettings { AutoTags = library?.General.AutoTags ?? false },
            Mtu = Mtu,
            Ipv4Only = Ipv4Only,
            Routing = library?.Routing ?? new RoutingSettings(),
            Tunnel = tunnel ?? new TunnelPreferences()
        };
    }

    private static Settings Prepare(Library plan, bool tun, bool configured)
    {
        try
        {
            var prefs = configured ? plan.Tunnel : null;
            var mtu = Math.Clamp(plan.Mtu, 1280, 1500);
            if (prefs?.Validate(plan.Mtu) is { } problem) throw new EngineFailure(problem);
            var options = new JsonObject();
            var root = new JsonObject
            {
                ["log_level"] = "none",
                ["socks_port"] = prefs?.SocksPort ?? 0,
                ["tun"] = new JsonObject { ["enabled"] = tun, ["mtu"] = mtu, ["ipv4_only"] = plan.Ipv4Only },
                ["options"] = options
            };
            RoutingConfig.Apply(options, root, plan);
            var entry = plan.Find(plan.Entry);
            if (root["shared_outbounds"] is JsonArray shared)
                AddHelpers(shared, entry, prefs);
            return new Settings(tun, entry, prefs, plan.Routing.RusDirect, root.ToJsonString());
        }
        catch (EngineFailure) { throw; }
        catch { throw new EngineFailure("Проверьте правила, группы и параметры подключения."); }
    }

    internal static bool SupportsExit(Server server) =>
        server.Protocol.ToLowerInvariant() is not ("hysteria2" or "hy2" or "tuic" or "wireguard" or "wg");

    internal static JsonNode ConnectionProfile(Server server, Server? entry, TunnelPreferences? prefs,
        bool shared, bool rusDirect)
    {
        if (!rusDirect) return Profile(server, entry, prefs, shared);
        // Only the live connection needs IPOnDemand. Keep source links intact.
        bool expandLink = !shared && entry == null && prefs?.Yggdrasil != true &&
            !server.Profile.TrimStart().StartsWith('{');
        JsonNode profile;
        try { profile = Profile(server, entry, prefs, shared || expandLink); }
        catch (EngineFailure) when (expandLink)
        {
            profile = Profile(server, entry, prefs, false);
        }
        return RusRouting.ApplyStrategy(profile);
    }

    // Shared named outbounds are merged by veil-core only into object profiles.
    // Preserve native subscription parsing for simple links without a dial plan.
    internal static JsonNode Profile(Server server, Server? entry, TunnelPreferences? prefs, bool shared)
    {
        var raw = server.Profile.Trim();
        if (entry?.Id == server.Id) entry = null;
        bool native = !shared && entry == null && prefs?.Yggdrasil != true;
        if (native && !raw.StartsWith('{')) return new JsonArray(raw);
        if (entry != null && !SupportsExit(server)) throw new EngineFailure("Протокол сервера не поддерживает выход из цепочки.");
        var primaryLink = OutboundCodec.Parse(server, "proxy", native);
        if (native && primaryLink["type"] != null)
            return new JsonObject { ["outbounds"] = new JsonArray(primaryLink) };
        if (SupportsExit(server)) ApplyDial(primaryLink, entry, prefs);
        var exits = new JsonArray(primaryLink);
        AddHelpers(exits, entry, prefs);
        exits.Add(new JsonObject { ["protocol"] = "freedom", ["tag"] = "direct" });
        exits.Add(new JsonObject { ["protocol"] = "blackhole", ["tag"] = "block" });
        return new JsonObject { ["outbounds"] = exits };
    }

    internal static JsonObject Outbound(Server server, string tag, Library lib)
    {
        var node = OutboundCodec.Parse(server, tag);
        if (SupportsExit(server))
            ApplyDial(node, lib.Entry != server.Id ? lib.Find(lib.Entry) : null, lib.Tunnel);
        return node;
    }

    static void ApplyDial(JsonObject node, Server? entry, TunnelPreferences? prefs)
    {
        var settings = node["settings"] as JsonObject;
        var address = (settings?["vnext"] as JsonArray)?.FirstOrDefault()?["address"]
            ?? (settings?["servers"] as JsonArray)?.FirstOrDefault()?["address"] ?? settings?["address"];
        bool mesh = prefs?.Yggdrasil == true &&
            IPAddress.TryParse(address?.ToString(), out var ip) && ip.GetAddressBytes() is [2 or 3, ..] bytes && bytes.Length == 16;
        if (!mesh && entry == null) return;
        var stream = (node["streamSettings"] ??= new JsonObject { ["network"] = "tcp" }).AsObject();
        var sock = (stream["sockopt"] ??= new JsonObject()).AsObject();
        sock["dialerProxy"] = mesh ? "veil-mesh" : "veil-entry";
        sock["dialerProxyIp"] = true;
    }

    static void AddHelpers(JsonArray list, Server? entry, TunnelPreferences? prefs)
    {
        bool Needs(string tag) => list.OfType<JsonObject>().Any(
            o => o["streamSettings"]?["sockopt"]?["dialerProxy"]?.ToString() == tag);
        bool Included(string tag) => list.OfType<JsonObject>().Any(o => o["tag"]?.ToString() == tag);
        if (prefs?.Yggdrasil == true && Needs("veil-mesh") && !Included("veil-mesh"))
        {
            var peers = prefs.PeerUris;
            var ygg = new JsonObject { ["peers"] = JsonSerializer.SerializeToNode(peers), ["mtu"] = prefs.YggMtu };
            if (!string.IsNullOrWhiteSpace(prefs.PrivateKey)) ygg["private_key"] = prefs.PrivateKey.Trim();
            if (prefs.Password.Length != 0) ygg["password"] = prefs.Password;
            var helper = new JsonObject { ["tag"] = "veil-mesh", ["protocol"] = "yggdrasil", ["settings"] = ygg };
            if (prefs.UseChainEntry && entry != null && peers.Any(p => !p.StartsWith("quic://", StringComparison.OrdinalIgnoreCase)))
                helper["streamSettings"] = new JsonObject { ["sockopt"] = new JsonObject { ["dialerProxy"] = "veil-entry" } };
            list.Add(helper);
        }
        if (entry != null && Needs("veil-entry") && !Included("veil-entry"))
            list.Add(OutboundCodec.Parse(entry, "veil-entry"));
    }
}
