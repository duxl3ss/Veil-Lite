using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Veil.Windows.Strings;

namespace Veil.Windows;

internal static class RoutingConfig
{
    internal static readonly string[] Presets = ["global", "bypassLAN", "bypassChina", "bypassRussia", "custom"];
    internal static readonly string[] Targets = ["proxy", "direct", "block"];
    internal static readonly string[] Strategies = ["roundRobin", "random"];
    internal static readonly string[] Private =
        ["127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "::1/128", "fc00::/7", "fe80::/10"];

    internal static bool IsNetwork(string input)
    {
        if (input.StartsWith("geoip:")) return input.Length > 6 && !input.Any(char.IsWhiteSpace);
        var parts = input.Split('/');
        if (!IPAddress.TryParse(parts[0], out var ip)) return false;
        return parts.Length == 1 || parts.Length == 2 && uint.TryParse(parts[1], out uint bits)
            && bits <= ip.GetAddressBytes().Length * 8;
    }

    internal static string? Ports(string text)
    {
        var entries = text.Split([',', ' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        static int Number(string s) => s.All(char.IsAsciiDigit) && ushort.TryParse(s, out var port) ? port : 0;
        var normalized = new List<string>();
        foreach (var value in entries)
        {
            if (Number(value) > 0) { normalized.Add(value); continue; }
            var parts = value.Split([':', '-']);
            if (parts.Length != 2 || value == ":") return null;
            int lo = value.StartsWith(':') ? 1 : Number(parts[0]);
            int hi = value.EndsWith(':') ? 65535 : Number(parts[1]);
            if (lo == 0 || hi < lo) return null;
            normalized.Add($"{lo}-{hi}");
        }
        return normalized.Count == 0 ? null : string.Join(',', normalized);
    }

    internal static string? Validate(Library lib)
    {
        var settings = lib.Routing;
        if (!Presets.Contains(settings.Preset) || !Strategies.Contains(settings.Strategy))
            return "Выберите маршрут";
        if (settings.DnsEnabled)
        {
            if (settings.Resolvers.Count == 0) return F("DNS · {0} — проверьте адрес, порт и путь", "dns-1");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var resolver in settings.Resolvers)
            {
                if (string.IsNullOrWhiteSpace(resolver.Name) || !names.Add(resolver.Name.Trim()))
                    return "Укажите разные имена для серверов DNS";
                if (resolver.Address() == null) return F("DNS · {0} — проверьте адрес, порт и путь", resolver.Name);
            }
        }
        var groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in settings.Groups)
            if (string.IsNullOrWhiteSpace(group.Name) || !groups.Add(group.Name.Trim()))
                return "Укажите разные имена для групп серверов";

        foreach (var r in settings.Rules.Where(r => r.Enabled))
        {
            string label = string.IsNullOrWhiteSpace(r.Name) ? L("Новое правило") : r.Name;
            if (r.IPs.Length + r.Processes.Length + r.Domains.Length + r.Protocols.Length == 0 &&
                string.IsNullOrWhiteSpace(r.Port) && r.Network.Length == 0)
                return F("{0} — задайте хотя бы одно условие", label);
            if (r.Source && r.IPs.Length > 0) return F("{0} — для исходящих портов нельзя задать IP источника", label);
            if (r.IPs.Any(ip => !IsNetwork(ip))) return F("{0} — проверьте IP и маски подсетей", label);
            if (r.Domains.Any(d => string.IsNullOrWhiteSpace(d) || d.Contains("://") ||
                d.EndsWith(':') || d.Any(char.IsWhiteSpace)))
                return F("{0} — укажите домены без протокола и пробелов", label);
            if (r.Network is not ("" or "udp" or "tcp")) return F("{0} — проверьте транспорт", label);
            if (!string.IsNullOrWhiteSpace(r.Port) && Ports(r.Port) == null)
                return F("{0} — укажите порты от 1 до 65535 или диапазон", label);
            if (Targets.Contains(r.Target)) continue;
            if (r.Target.StartsWith("srv-") && lib.Find(r.Target[4..]) != null) continue;
            if (r.Target.StartsWith("grp-") && settings.Groups.FirstOrDefault(g => g.Id == r.Target[4..]) is { } found)
            {
                if (found.Resolve(lib).Length > 0) continue;
                return F("{0} — в группе «{1}» нет доступных серверов", label, found.Name);
            }
            return F("{0} — сервер или группа больше не доступны", label);
        }
        return null;
    }

    // VeilCoreProfileBuilder: addressed exceptions precede guards, which take
    // priority over application-wide routing. Each bucket preserves user order.
    internal static IEnumerable<RouteRule> Ordered(RoutingSettings s)
    {
        foreach (var rule in s.Rules.Where(r => r.Enabled && r.Addressed)) yield return rule;
        if (s.BlockAds) yield return new() { Target = "block", Domains = ["geosite:category-ads-all"] };
        bool country = s.Preset is "bypassChina" or "bypassRussia";
        if (country || s.Preset == "bypassLAN")
            yield return new() { Target = "direct", IPs = country ? [.. Private, "geoip:private"] : Private };
        foreach (var rule in s.Rules.Where(r => r.Enabled && !r.Addressed)) yield return rule;
        // Explicit rules have priority. RUS uses only embedded data.
        if (s.RusDirect)
            foreach (var rule in RusRouting.Rules()) yield return rule;
        if (country)
        {
            bool ru = s.Preset == "bypassRussia";
            yield return new() { Target = "direct", Domains = ru ? ["geosite:category-gov-ru", "geosite:category-ru"] : ["geosite:cn"] };
            yield return new() { Target = "direct", IPs = [ru ? "geoip:ru" : "geoip:cn"] };
        }
    }

    internal static JsonObject Match(RouteRule r)
    {
        var fields = new JsonObject();
        if (r.Domains.Length > 0)
            fields["domain"] = JsonSerializer.SerializeToNode(r.Domains.Select(d => d.Contains(':') ? d : "domain:" + d));
        if (r.IPs.Length > 0) fields["ip"] = JsonSerializer.SerializeToNode(r.IPs);
        if (r.Network != "") fields["network"] = r.Network;
        if (r.Processes.Length > 0)
            fields["processName"] = JsonSerializer.SerializeToNode(r.Processes.Select(Path.GetFileName));
        if (r.Protocols.Length > 0) fields["protocol"] = JsonSerializer.SerializeToNode(r.Protocols);
        if (!string.IsNullOrWhiteSpace(r.Port)) fields[r.Source ? "sourcePort" : "port"] = Ports(r.Port);
        return fields;
    }

    internal static void Apply(JsonObject options, JsonObject root, Library lib)
    {
        if (Validate(lib) is { } error) throw new EngineFailure(error);
        var s = lib.Routing;
        var rules = new JsonArray();
        var outbounds = new JsonArray();
        var balancers = new JsonArray();
        var tags = new HashSet<string>();
        string Ensure(Server server)
        {
            var tag = "srv-" + server.Id;
            if (tags.Add(tag)) outbounds.Add(VpnEngine.Outbound(server, tag, lib));
            return tag;
        }
        foreach (var rule in Ordered(s))
        {
            if (rule.UsesGeo)
            {
                if (!RoutingAssets.GeoReady) throw new EngineFailure(RoutingAssets.GeoHint);
                root["geo_dir"] = RoutingAssets.GeoDirectory;
            }
            var entry = Match(rule);
            if (rule.Target.StartsWith("srv-"))
                entry["outboundTag"] = Ensure(lib.Find(rule.Target[4..])!);
            else if (rule.Target.StartsWith("grp-"))
            {
                var group = s.Groups.First(g => g.Id == rule.Target[4..]);
                var members = group.Resolve(lib);
                if (group.Balance && members.Length > 1)
                {
                    if (tags.Add(rule.Target))
                        balancers.Add(JsonSerializer.SerializeToNode(new
                        {
                            tag = rule.Target,
                            selector = members.Select(Ensure).ToArray(),
                            strategy = new { type = s.Strategy }
                        }));
                    entry["balancerTag"] = rule.Target;
                }
                else entry["outboundTag"] = Ensure(members.FirstOrDefault(m => m.Id == group.Selected) ?? members[0]);
            }
            else entry["outboundTag"] = rule.Target;
            rules.Add(entry);
        }
        if (outbounds.Count > 0) root["shared_outbounds"] = outbounds;
        if (balancers.Count > 0) root["shared_balancers"] = balancers;
        options["routingMode"] = "custom";
        options["routingRules"] = rules;
        options["fakeDns"] = s.DnsEnabled && s.FakeDns;
        options["ipv4Only"] = lib.Ipv4Only;
        options["dns"] = s.DnsEnabled ? JsonSerializer.SerializeToNode(s.Resolvers.Select(d => d.Address())) : new JsonArray();
    }
}
