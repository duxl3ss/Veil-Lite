using System.Text.Json.Nodes;

namespace Veil.Windows;

// Data is part of the verified client release. Enabling or changing the mode
// never downloads a third-party list and never copies it into the profile vault.
internal static class RusRouting
{
    internal const string Hint = "Прямое соединение с российскими сайтами и IP-адресами. Сайты видят ваш реальный IP.";
    internal static readonly Lazy<string[]> Networks = new(() => Read("networks").ToArray());
    internal static readonly Lazy<string[]> Domains = new(CompactDomains);

    private static IEnumerable<string> Read(string name)
    {
        using var stream = typeof(RusRouting).Assembly.GetManifestResourceStream($"Veil.Windows.Rus.{name}.txt")
            ?? throw new InvalidDataException();
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0) yield return line;
    }

    private static string[] CompactDomains()
    {
        // A single domain:ru covers both the apex and subdomains of every .ru
        // entry in the inventory. Test suffixes only at DNS label boundaries.
        var names = Read("domains").ToHashSet(StringComparer.Ordinal);
        return names.Where(name =>
        {
            if (name.StartsWith("full:", StringComparison.Ordinal)) return true;
            for (int i = name.IndexOf('.'); i >= 0; i = name.IndexOf('.', i + 1))
                if (names.Contains(name[(i + 1)..])) return false;
            return true;
        }).Order(StringComparer.Ordinal).ToArray();
    }

    internal static IEnumerable<RouteRule> Rules()
    {
        // Each matcher in one Veil rule must match. These two alternatives are OR.
        yield return new() { Target = "direct", Domains = Domains.Value };
        // A pure IP route gets exported into the Windows routing table by
        // veil-core 0.2.7. Match all usable ports inside the engine instead.
        yield return new() { Target = "direct", IPs = Networks.Value, Port = "1-65535" };
    }

    internal static JsonNode ApplyStrategy(JsonNode profile)
    {
        if (profile is not JsonObject obj || obj["outbounds"] is not JsonArray list ||
            !list.OfType<JsonObject>().Any(o => o["protocol"] != null))
            return profile; // Keep native subscription / sing-box decoding intact.

        // The core reads the resolution strategy from the selected profile, not
        // from options.routingRules. This also covers a hostname sent to SOCKS.
        var routing = (obj["routing"] ??= new JsonObject()).AsObject();
        routing["domainStrategy"] = "IPOnDemand";

        return profile;
    }
}
