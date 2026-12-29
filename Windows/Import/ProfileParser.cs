using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using static Veil.Windows.Strings;

namespace Veil.Windows;

// Keep the full profile for veil-core. Only decode the fields necessary to display,
// group and reconcile a node. Credentials and signed queries must survive round trips.
internal static class ProfileParser
{
    private sealed record Entry(string Profile, string Proto, string Host, int Port,
        string Credential, string Name, string? Transport = null)
    {
        internal string Identity => $"{Proto}|{Host.ToLowerInvariant()}|{Port}|{Credential}";
        internal Server ToServer()
        {
            string title = Label(Name).Split("?serverDescription=", 2)[0].Trim();
            string country = Country(ref title);
            return new Server(Guid.NewGuid().ToString("N"), title.Length > 0 ? title : Host,
                country, Proto, Profile);
        }
    }

    internal static string Label(string value) =>
        string.Concat(value.Where(c => !char.IsControl(c) && c is not (>= '\u202a' and <= '\u202e')
            and not (>= '\u2066' and <= '\u2069')).Take(256)).Trim();

    internal static string? Decode(string value)
    {
        string clean = value.Replace('-', '+').Replace('_', '/');
        if (clean.Any(char.IsWhiteSpace)) clean = string.Concat(clean.Where(c => !char.IsWhiteSpace(c)));
        if (clean.Length % 4 == 1) return null;
        try
        {
            var bytes = Convert.FromBase64String(clean.PadRight((clean.Length + 3) / 4 * 4, '='));
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException) { return null; }
    }

    internal static string Unwrap(string text)
    {
        var value = text.Trim().TrimStart('\ufeff').TrimStart();
        return value.Contains("://") || value.StartsWith('{') || value.StartsWith('[')
            ? value : Decode(value)?.Trim().TrimStart('\ufeff').TrimStart() ?? value;
    }

    internal static List<Server> Parse(string text, bool manual, CancellationToken token)
    {
        List<Server> servers = [];
        try
        {
            if (text.StartsWith("[Interface]", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith('#') && text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase))
                text = WireGuardLink(text);
            if (text.StartsWith('[') || text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                bool list = root.ValueKind == JsonValueKind.Array;
                IEnumerable<JsonElement> items = list ? root.EnumerateArray() : [root];
                long expanded = 0;
                foreach (var item in items)
                {
                    token.ThrowIfCancellationRequested();
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        if (Link(item.GetString()!.Trim(), false) is { } entry) servers.Add(entry.ToServer());
                    }
                    else if (item.ValueKind == JsonValueKind.Object)
                        foreach (var profile in JsonProfiles(item, list))
                        {
                            token.ThrowIfCancellationRequested();
                            // Multi-outbound Xray configs with routing must carry their shared context.
                            // Bound the expanded result even if the transfer itself was small.
                            expanded += profile.Profile.Length;
                            if (expanded > 32L * 1024 * 1024)
                                throw new InvalidDataException(L("Слишком большой набор профилей."));
                            servers.Add(profile.ToServer());
                        }
                }
            }
            else
            {
                var single = manual && text.IndexOfAny(['\n', '\r']) < 0;
                using var reader = new StringReader(text);
                while (reader.ReadLine() is { } raw)
                {
                    token.ThrowIfCancellationRequested();
                    if (Link(raw.Trim(), single) is { } entry) servers.Add(entry.ToServer());
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            throw new InvalidDataException(L("Проверьте формат конфигурации сервера."));
        }
        if (servers.Count == 0)
            throw new InvalidDataException(text.StartsWith("proxies:", StringComparison.Ordinal)
                ? L("Профили Mihomo YAML не поддерживаются.") : L("Не найдено поддерживаемых серверов."));
        return servers;
    }

    internal static string Identity(Server server) => ReadEntry(server)?.Identity ?? server.Profile;

    internal static (string Host, int Port)? Endpoint(Server server) => Endpoint(server, out _);

    internal static (string Host, int Port)? Endpoint(Server server, out bool datagram)
    {
        datagram = false;
        if (ReadEntry(server) is not { } entry) return null;
        // Match the selected outbound, not an arbitrary query, title or fallback.
        datagram = entry.Proto is "Hysteria2" or "TUIC" or "WireGuard" ||
            entry.Transport?.ToLowerInvariant() is "quic" or "kcp" or "mkcp" or "hysteria" or "udp";
        string host = entry.Host;
        if (host.StartsWith('[') && host.EndsWith(']')) host = host[1..^1];
        return Uri.CheckHostName(host) == UriHostNameType.Unknown ? null : (host, entry.Port);
    }

    private static Entry? ReadEntry(Server server)
    {
        try
        {
            if (!server.Profile.StartsWith('{')) return Link(server.Profile, true);
            using var doc = JsonDocument.Parse(server.Profile);
            // JsonProfiles already puts the selected outbound first at import time.
            return JsonProfiles(doc.RootElement, false).FirstOrDefault();
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
        {
            return null;
        }
    }

    internal static bool LooksLikeHttpProxy(string text, Uri url)
    {
        if (url.AbsolutePath != "/") return false;
        var host = text.Split("://", 2)[^1].Split('/', '?', '#')[0];
        return url.UserInfo.Length != 0 || (host.LastIndexOf(':') > host.LastIndexOf(']') &&
            Fields(url).Keys.All(k => k.ToLowerInvariant() is "sni" or "peer" or "insecure" or
                "allowinsecure" or "alpn" or "fp" or "path" or "remarks" or "remark"));
    }

    private static Entry? Link(string raw, bool explicitProxy)
    {
        var split = raw.IndexOf("://", StringComparison.Ordinal);
        if (split <= 0 || raw.Length > 65535) return null;
        string scheme = raw[..split].ToLowerInvariant();
        var protocol = Protocol(scheme);
        if (protocol == null) return null;
        var body = raw[(split + 3)..].Split('#', 2);
        string title = body.Length == 2 ? Uri.UnescapeDataString(body[1]) : "";
        var payload = body[0].Split('?', 2)[0];
        if (scheme == "vmess" && !payload.Contains('@'))
        {
            if (Decode(payload) is not { } json) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var o = doc.RootElement;
                var host = Value(o, "add");
                var id = Value(o, "id");
                if (!Port(Value(o, "port"), out int p) || id == "" || host == "") return null;
                return new Entry(raw, protocol, host, p, id, Value(o, "ps") is { Length: > 0 } ps ? ps : title, Value(o, "net"));
            }
            catch (JsonException) { return null; }
        }
        string normalized = raw;
        if (protocol is "SS" or "SOCKS" && !payload.Contains('@') && !payload.Contains(':')
            && Decode(Uri.UnescapeDataString(payload)) is { } encoded && encoded.Contains('@'))
        {
            var i = encoded.LastIndexOf('@');
            normalized = scheme + "://" + Uri.EscapeDataString(encoded[..i]) + encoded[i..];
        }
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var u) || u.Host.Length == 0 ||
            u.Host.Any(char.IsWhiteSpace)) return null;
        var q = Fields(u);
        if (title.Length == 0) title = q.GetValueOrDefault("remarks") ?? q.GetValueOrDefault("remark") ?? "";
        string auth = Uri.UnescapeDataString(u.UserInfo);
        string endpoint = u.Host;
        int port = u.Port;
        switch (protocol)
        {
            case "HTTP" or "HTTPS":
                if ((scheme == "http" || !explicitProxy) && !LooksLikeHttpProxy(raw, u)) return null;
                break;
            case "WireGuard":
                if (auth == "" && !q.ContainsKey("privatekey") && !q.ContainsKey("secretkey")) return null;
                auth = q.GetValueOrDefault("publickey") ?? q.GetValueOrDefault("public_key") ??
                    q.GetValueOrDefault("peer_public_key") ?? "";
                if (auth == "") return null;
                break;
            case "SOCKS" when scheme == "tg":
                if (u.Host != "socks" || !Port(q.GetValueOrDefault("port"), out port)) return null;
                endpoint = q.GetValueOrDefault("server") ?? "";
                auth = q.GetValueOrDefault("user") + ":" + q.GetValueOrDefault("pass");
                break;
            case "SOCKS": break;
            case "SS":
                if (!auth.Contains(':')) auth = Decode(auth) ?? "";
                if (!auth.Contains(':') || auth.EndsWith(':')) return null;
                break;
            default:
                if (auth.Length == 0) return null;
                break;
        }
        if (port is < 1 or > 65535 || endpoint == "") return null;
        return new Entry(raw, protocol, endpoint, port, auth, title, q.GetValueOrDefault("type") ?? q.GetValueOrDefault("network"));
    }

    private static Dictionary<string, string> Fields(Uri uri)
    {
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = field.Split('=', 2);
            query[Uri.UnescapeDataString(pair[0])] = pair.Length == 2 ? Uri.UnescapeDataString(pair[1]) : "";
        }
        return query;
    }

    private static string? Protocol(string type) => type.ToLowerInvariant() switch
    {
        "vless" => "VLESS",
        "vmess" => "VMess",
        "trojan" => "Trojan",
        "ss" or "shadowsocks" => "SS",
        "hysteria2" or "hy2" => "Hysteria2",
        "tuic" => "TUIC",
        "anytls" => "AnyTLS",
        "wireguard" or "wg" => "WireGuard",
        "socks" or "socks5" or "socks4" or "socks4a" or "socks5h" or "tg" => "SOCKS",
        "http" => "HTTP",
        "https" => "HTTPS",
        _ => null
    };

    private static bool Port(string? value, out int port) =>
        int.TryParse(value, out port) && port is > 0 and <= 65535;

    private static JsonElement Child(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var field) ? field : default;

    private static string Value(JsonElement item, string key)
    {
        var field = Child(item, key);
        return field.ValueKind is JsonValueKind.Number or JsonValueKind.String ? field.ToString() : "";
    }

    private static IEnumerable<JsonElement> Children(JsonElement parent, string key) =>
        Child(parent, key) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    private static IEnumerable<Entry> JsonProfiles(JsonElement item, bool list)
    {
        var label = Value(item, "remarks");
        var candidates = Children(item, "outbounds").Concat(Children(item, "endpoints"));
        bool independent = item.EnumerateObject().All(p => p.Name == "outbounds");
        string? preserved = null;
        foreach (var o in candidates)
        {
            bool singBox = Value(o, "type") != "";
            var type = Value(o, singBox ? "type" : "protocol");
            var protocol = !singBox && type == "hysteria" && Value(Child(o, "settings"), "version") == "2"
                ? "Hysteria2" : Protocol(type);
            if (protocol == null) continue;
            var settings = Child(o, "settings");
            var target = Children(settings, "vnext").Concat(Children(settings, "servers")).FirstOrDefault();
            if (target.ValueKind == JsonValueKind.Undefined) target = settings;
            var user = Children(target, "users").FirstOrDefault();
            var peer = Children(singBox ? o : settings, "peers").FirstOrDefault();
            string host = singBox ? Value(o, "server") : Value(target, "address");
            var portText = singBox ? Value(o, "server_port") : Value(target, "port");
            if (protocol == "WireGuard" && host == "")
            {
                if (Value(peer, "address") is { Length: > 0 } address)
                { host = address; portText = Value(peer, "port"); }
                else if (Uri.TryCreate("wg://" + Value(peer, "endpoint"), UriKind.Absolute, out var endpoint))
                { host = endpoint.Host; portText = endpoint.Port.ToString(); }
            }
            if (host == "" || !Port(portText, out var port)) continue;
            var auth = singBox
                ? Value(o, "uuid") + Value(o, "password") + Value(o, "username") + Value(peer, "public_key")
                : Value(user, "id") + Value(target, "password") + Value(user, "user") + Value(user, "pass")
                    + Value(peer, "publicKey") + Value(peer, "public_key");
            string title = label.Length > 0 ? label : Value(o, "tag");
            string transport = singBox ? Value(Child(o, "transport"), "type") : Value(Child(o, "streamSettings"), "network");
            // A named/list Xray config is one whole profile, with its routing, fallback,
            // DNS and balancers. For individual nodes put the selected outbound first.
            if (!singBox && (list || label != ""))
            {
                yield return new Entry(item.GetRawText(), protocol, host, port, auth, title, transport);
                yield break;
            }
            string profile;
            if (singBox || independent)
            {
                // The desktop runner accepts sing-box WireGuard endpoints as outbounds.
                profile = "{\"outbounds\":[" + o.GetRawText() + "]}";
            }
            else
            {
                preserved ??= item.GetRawText();
                if (Children(item, "outbounds").First().Equals(o)) profile = preserved;
                else
                {
                    var config = JsonNode.Parse(preserved)!.AsObject();
                    config["outbounds"] = new JsonArray(Children(item, "outbounds").OrderByDescending(x => x.Equals(o))
                        .Select(x => JsonNode.Parse(x.GetRawText())).ToArray());
                    profile = config.ToJsonString();
                }
            }
            yield return new Entry(profile, protocol, host, port, auth, title, transport);
        }
    }

    private static string WireGuardLink(string body)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in body.Split('\n'))
        {
            var pair = line.Split('#', 2)[0].Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2) values.TryAdd(pair[0], pair[1]);
        }
        if (!values.TryGetValue("PrivateKey", out var key) || !values.TryGetValue("PublicKey", out var peer) ||
            !values.TryGetValue("Endpoint", out var endpoint)) return "";
        string link = $"wireguard://{Uri.EscapeDataString(key)}@{endpoint}?publickey={Uri.EscapeDataString(peer)}";
        foreach (var name in new[] { "address", "presharedkey", "mtu", "allowedips", "reserved" })
            if (values.TryGetValue(name, out var v)) link += $"&{name}={Uri.EscapeDataString(v.Replace(" ", ""))}";
        return link;
    }

    private static string Country(ref string title)
    {
        var flags = title.EnumerateRunes().Take(2).Select(r => r.Value - 0x1F1E6).ToArray();
        if (flags.Length == 2 && flags.All(i => i is >= 0 and < 26))
        {
            title = title[4..].TrimStart();
            return new string([(char)('A' + flags[0]), (char)('A' + flags[1])]);
        }
        if (title.Length >= 4 && title[0] == '[' && title[3] == ']' &&
            char.IsAsciiLetter(title[1]) && char.IsAsciiLetter(title[2])) return title[1..3].ToUpperInvariant();
        return "";
    }
}
