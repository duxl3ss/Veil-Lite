using System.Net;
using System.Net.Sockets;

namespace Veil.Windows;

internal sealed class RoutingSettings
{
    public string Preset { get; set; } = "global";
    public bool RusDirect { get; set; }
    internal bool UsesGeo => BlockAds || Preset is "bypassChina" or "bypassRussia" || Rules.Any(r => r.Enabled && r.UsesGeo);
    internal RouteRule? FindQuickRule(RouteRule preset) =>
        Rules.Find(rule => rule.QuickRoute != null && rule.QuickRoute == preset.QuickRoute);
    public bool BlockAds { get; set; }
    public string Strategy { get; set; } = "roundRobin";
    public List<RouteRule> Rules { get; set; } = [];
    public List<RouteGroup> Groups { get; set; } = [];
    public bool DnsEnabled { get; set; }
    public bool FakeDns { get; set; }
    public List<RouteResolver> Resolvers { get; set; } = [];
}

internal sealed class RouteRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    // Only the preset picker assigns this identity. A custom label, even an
    // exact translation of a preset, must never authorize removal of a rule.
    public string? QuickRoute { get; set; }
    internal string DisplayName => QuickRoute == null ? Name : Strings.L(Name);
    internal void Rename(string text)
    {
        QuickRoute = null;
        Name = text;
    }
    public string Target { get; set; } = "proxy";
    public bool Enabled { get; set; } = true;
    public string[] Domains { get; set; } = [];
    public string[] IPs { get; set; } = [];
    public string Port { get; set; } = "";
    public bool Source { get; set; }
    public string[] Processes { get; set; } = [];
    public string[] Protocols { get; set; } = [];
    public string Network { get; set; } = "";
    internal bool Addressed => !Source && (Domains.Length + IPs.Length > 0);
    internal bool UsesGeo => Domains.Any(d => d.StartsWith("geosite:")) || IPs.Any(a => a.StartsWith("geoip:"));
}

internal sealed class RouteGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public bool Balance { get; set; }
    public string Selected { get; set; } = "";
    public List<string> Members { get; set; } = [];
    public bool Automatic { get; set; }
    public List<string> Sources { get; set; } = [];
    public string[] Countries { get; set; } = [];
    public string[] Tags { get; set; } = [];
    public string[] Protocols { get; set; } = [];
    public string Search { get; set; } = "";
    public bool ExcludeHidden { get; set; } = true;

    internal Server[] Resolve(Library lib)
    {
        if (!Automatic)
        {
            var byId = lib.All.ToDictionary(s => s.Id);
            return Members.Select(id => byId.GetValueOrDefault(id)).OfType<Server>().ToArray();
        }
        static bool Match(string[] accepted, string value) =>
            accepted.Length == 0 || accepted.Contains(value, StringComparer.OrdinalIgnoreCase);
        return lib.Sources.Where(src => Sources.Count == 0 || Sources.Contains(src.Id))
            .SelectMany(src => src.Servers)
            .Where(s => (!s.Hidden || !ExcludeHidden) && Match(Countries, s.Country) &&
                Match(Protocols, s.Protocol) && (Tags.Length == 0 || ServerFacets.Tags(s, lib.General.AutoTags).Any(t => Match(Tags, t))) &&
                s.Title.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}

internal sealed class RouteResolver
{
    public string Name { get; set; } = "";
    public string Protocol { get; set; } = "https";
    public string Host { get; set; } = "";
    public string Port { get; set; } = "";
    public string Path { get; set; } = "/dns-query";
    internal bool IsWeb => Protocol == "https";
    internal static readonly string[] Protocols = ["https", "tls", "udp", "tcp"];

    internal string? Address()
    {
        var host = Host.Trim().Trim('[', ']');
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || !Protocols.Contains(Protocol)) return null;
        if (IPAddress.TryParse(host, out var ip))
            host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{ip}]" : ip.ToString();
        else if (Protocol == "udp")
            return null; // The core requires a literal address for UDP.
        if (!string.IsNullOrWhiteSpace(Port))
        {
            if (!ushort.TryParse(Port.Trim(), out var number) || number == 0) return null;
            host += $":{number}";
        }
        if (Protocol == "udp") return host;
        if (!IsWeb) return $"{Protocol}://{host}";
        var path = string.IsNullOrWhiteSpace(Path) ? "/dns-query" : Path.Trim();
        if (!path.StartsWith('/') || path.Any(char.IsWhiteSpace) || path.Contains('#')) return null;
        return $"https://{host}{path}";
    }
}
