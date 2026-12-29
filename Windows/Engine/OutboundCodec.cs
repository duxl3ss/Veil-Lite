using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows;

// A named route or an extra dial hop needs the native outbound, rather than a
// subscription link. Follow the same schema as VeilCoreProfileBuilder on macOS.
internal static class OutboundCodec
{
    static bool IsProxy(JsonNode? kind) => kind?.ToString() is
        "vless" or "vmess" or "trojan" or "shadowsocks" or "socks" or "http" or "hysteria" or "hysteria2"
        or "tuic" or "wireguard" or "anytls";

    static EngineFailure Invalid() => new("Не удалось использовать профиль в цепочке или правиле. Проверьте конфигурацию сервера.");

    // Imported profiles describe an endpoint. Only local settings may add
    // DNS servers, routing, relays or balancers. Reject imported chains rather
    // than silently opening a connection that would skip a required relay.
    static void CheckEndpoint(JsonNode? node)
    {
        if (node is JsonArray items)
            foreach (var item in items) CheckEndpoint(item);
        if (node is not JsonObject fields) return;
        foreach (var (key, value) in fields)
        {
            if (value == null) continue;
            if (key.Equals("proxySettings", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("dialerProxy", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("detour", StringComparison.OrdinalIgnoreCase))
                throw Invalid();
            CheckEndpoint(value);
        }
    }

    internal static JsonObject Parse(Server server, string tag, bool native = false)
    {
        try
        {
            string raw = server.Profile.Trim();
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string protocol = server.Protocol.ToLowerInvariant();
            if (raw.StartsWith('{'))
            {
                var outbounds = JsonNode.Parse(raw)!["outbounds"]!.AsArray();
                CheckEndpoint(outbounds);
                var item = outbounds.OfType<JsonObject>().First(o => IsProxy(o["protocol"] ?? o["type"]));
                if (item["protocol"] != null)
                {
                    var outbound = new JsonObject { ["tag"] = tag };
                    foreach (var key in new[] { "protocol", "settings", "streamSettings", "mux" })
                        if (item[key] is { } value) outbound[key] = value.DeepClone();
                    return outbound;
                }
                if (native)
                {
                    item["tag"] = tag;
                    return item.DeepClone().AsObject();
                }
                foreach (var (key, value) in item)
                    if (key != "type" && value is JsonValue scalar) fields[key] = scalar.ToString();
                if (item["tls"] is JsonObject tls && tls["enabled"]?.ToString() == "true")
                {
                    fields["security"] = "tls";
                    fields["sni"] = tls["server_name"]?.ToString() ?? "";
                    fields["insecure"] = tls["insecure"]?.ToString() ?? "";
                    if (tls["alpn"] is JsonArray alpn) fields["alpn"] = string.Join(",", alpn);
                    if (tls["utls"]?["fingerprint"] != null) fields["fp"] = tls["utls"]!["fingerprint"]!.ToString();
                    if (tls["reality"] is JsonObject reality && reality["enabled"]?.ToString() == "true")
                    {
                        fields["security"] = "reality";
                        fields["pbk"] = reality["public_key"]!.ToString();
                        fields["sid"] = reality["short_id"]?.ToString() ?? "";
                    }
                }
                if (item["transport"] is JsonObject transport)
                {
                    fields["net"] = transport["type"]?.ToString() ?? "tcp";
                    fields["path"] = transport["path"]?.ToString() ?? "";
                    fields["host"] = transport["headers"]?["Host"]?.ToString() ?? "";
                    fields["serviceName"] = transport["service_name"]?.ToString() ?? "";
                }
                return Build(tag, protocol, fields["server"], int.Parse(fields["server_port"]),
                    fields.GetValueOrDefault("uuid") ?? fields.GetValueOrDefault("password") ?? "", fields);
            }
            int split = raw.IndexOf("://", StringComparison.Ordinal);
            if (split < 1) throw Invalid();
            string scheme = raw[..split].ToLowerInvariant();
            string payload = raw[(split + 3)..].Split('?', '#')[0];
            if (protocol == "vmess" && !payload.Contains('@'))
            {
                var item = JsonNode.Parse(ProfileParser.Decode(payload) ?? throw Invalid())!.AsObject();
                foreach (var (key, value) in item)
                    if (value != null) fields[key] = value.ToString();
                fields["security"] = fields.GetValueOrDefault("tls") ?? "none";
                return Build(tag, protocol, fields["add"], int.Parse(fields["port"]), fields["id"], fields);
            }
            if (protocol is "socks" or "ss" && !payload.Contains('@') && !payload.Contains(':') &&
                ProfileParser.Decode(Uri.UnescapeDataString(payload)) is { } decoded)
            {
                int at = decoded.LastIndexOf('@');
                if (at >= 0) raw = scheme + "://" + Uri.EscapeDataString(decoded[..at])
                    + decoded[at..] + raw[(split + 3 + payload.Length)..];
            }
            var uri = new Uri(raw);
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = part.Split('=', 2);
                if (pair.Length > 1) fields[Uri.UnescapeDataString(pair[0])] = Uri.UnescapeDataString(pair[1]);
            }
            string auth = Uri.UnescapeDataString(uri.UserInfo);
            if (protocol is "socks" or "ss" && !auth.Contains(':') && ProfileParser.Decode(auth) is { } credentials
                && credentials.Contains(':')) auth = credentials;
            if (scheme == "tg")
                return Build(tag, "socks", fields["server"], int.Parse(fields["port"]),
                    fields.GetValueOrDefault("user") + ":" + fields.GetValueOrDefault("pass"), fields);
            fields["version"] = scheme switch { "socks4a" => "4a", "socks4" => "4", _ => "5" };
            return Build(tag, protocol, uri.Host.Trim('[', ']'), uri.Port, auth, fields);
        }
        catch (EngineFailure) { throw; }
        catch { throw Invalid(); }
    }

    static JsonObject Build(string tag, string proto, string address, int port, string auth, Dictionary<string, string> q)
    {
        if (port is < 1 or > 65535 || address.Length == 0) throw Invalid();
        string Opt(string key, string alt = "") => q.TryGetValue(key, out string? v) && v.Length > 0 ? v : alt;
        static JsonArray ArrayOf(string text) => JsonSerializer.SerializeToNode(text.Split(',', StringSplitOptions.TrimEntries |
            StringSplitOptions.RemoveEmptyEntries))!.AsArray();
        var endpoint = new JsonObject { ["address"] = address, ["port"] = port };
        var settings = new JsonObject();
        var outbound = new JsonObject { ["tag"] = tag, ["settings"] = settings, ["protocol"] = proto };
        var fields = auth.Split(':', 2);
        var stream = new JsonObject();
        switch (proto)
        {
            case "vless" or "vmess":
                var user = new JsonObject { ["id"] = auth };
                if (proto == "vless")
                {
                    user["encryption"] = Opt("encryption", "none");
                    if (Opt("flow") != "") user["flow"] = Opt("flow");
                }
                else
                {
                    user["alterId"] = int.TryParse(Opt("aid", Opt("alter_id")), out int aid) ? aid : 0;
                    user["security"] = Opt("scy", "auto");
                }
                endpoint["users"] = new JsonArray(user);
                settings["vnext"] = new JsonArray(endpoint);
                break;
            case "trojan" or "ss":
                if (proto == "ss")
                {
                    outbound["protocol"] = "shadowsocks";
                    endpoint["method"] = Opt("method", fields[0]);
                    endpoint["password"] = fields.Length > 1 ? fields[1] : Opt("password");
                }
                else endpoint["password"] = auth;
                settings["servers"] = new JsonArray(endpoint);
                break;
            case "socks" or "http" or "https":
                outbound["protocol"] = proto == "socks" ? "socks" : "http";
                string login = q.ContainsKey("username") ? Opt("username") : fields[0];
                if (login.Length > 0)
                    endpoint["users"] = new JsonArray(new JsonObject
                    {
                        ["user"] = login,
                        ["pass"] = fields.Length > 1 ? fields[1] : Opt("password")
                    });
                settings["servers"] = new JsonArray(endpoint);
                settings["version"] = Opt("version", "5");
                break;
            case "tuic" or "anytls":
                if (proto == "tuic")
                {
                    endpoint["uuid"] = fields[0];
                    endpoint["congestion_control"] = Opt("congestion_control", "bbr");
                    endpoint["udp_relay_mode"] = Opt("udp_relay_mode", "native");
                }
                endpoint["password"] = proto == "anytls" ? auth : fields.Length > 1 ? fields[1] : Opt("password");
                outbound["settings"] = endpoint;
                break;
            case "hysteria2" or "hy2":
                outbound["protocol"] = "hysteria";
                endpoint["version"] = 2;
                outbound["settings"] = endpoint;
                stream["hysteriaSettings"] = new JsonObject { ["version"] = 2, ["auth"] = auth };
                if (Opt("obfs") != "")
                    stream["finalmask"] = JsonSerializer.SerializeToNode(new
                    {
                        udp = new[] { new { type = Opt("obfs"), settings = new { password = Opt("obfs-password") } } }
                    });
                break;
            case "wireguard" or "wg":
                endpoint["public_key"] = Opt("publickey", Opt("public_key", Opt("peer_public_key")));
                if (Opt("presharedkey") != "") endpoint["pre_shared_key"] = Opt("presharedkey");
                if (Opt("reserved") != "")
                    endpoint["reserved"] = JsonSerializer.SerializeToNode(Opt("reserved").Split(',').Select(byte.Parse));
                settings["peers"] = new JsonArray(endpoint);
                settings["address"] = ArrayOf(Opt("address", "10.0.0.2/32"));
                settings["private_key"] = Opt("privatekey", Opt("secretkey", auth));
                if (int.TryParse(Opt("mtu"), out var mtu)) settings["mtu"] = mtu;
                return outbound;
            default: throw Invalid();
        }

        string network = proto is "hysteria2" or "hy2" ? "hysteria" :
            Opt("net", proto == "vmess" ? "tcp" : Opt("type", "tcp"));
        string security = Opt("security", proto is "trojan" or "https" or "hysteria2" or "hy2" or "tuic" or "anytls"
            ? "tls" : "none");
        if (security is not ("tls" or "reality" or "none")) throw Invalid();
        stream["network"] = network;
        stream["security"] = security;
        if (security != "none")
        {
            var tls = new JsonObject { ["serverName"] = Opt("sni", Opt("peer", address)) };
            if (Opt("fp") != "") tls["fingerprint"] = Opt("fp");
            if (security == "reality")
            {
                tls["publicKey"] = Opt("pbk", Opt("publicKey"));
                tls["shortId"] = Opt("sid", Opt("shortId"));
                if (Opt("spx") != "") tls["spiderX"] = Opt("spx");
            }
            else
            {
                tls["allowInsecure"] = Opt("allowInsecure", Opt("insecure")) is "1" or "true";
                string alpn = Opt("alpn", proto is "hysteria2" or "hy2" or "tuic" ? "h3" : proto == "anytls" ? "h2,http/1.1" : "");
                if (alpn != "") tls["alpn"] = ArrayOf(alpn);
            }
            stream[security + "Settings"] = tls;
        }
        if (network is "ws" or "http" or "xhttp")
        {
            var transport = new JsonObject { ["path"] = Opt("path", "/") };
            if (Opt("host") != "")
            {
                if (network == "ws") transport["headers"] = new JsonObject { ["Host"] = Opt("host") };
                else if (network == "http") transport["host"] = ArrayOf(Opt("host"));
                else transport["host"] = Opt("host");
            }
            if (network == "xhttp")
            {
                if (Opt("mode") != "") transport["mode"] = Opt("mode");
                if (Opt("extra") != "") transport["extra"] = JsonNode.Parse(Opt("extra"));
            }
            stream[network + "Settings"] = transport;
        }
        if (network == "grpc") stream["grpcSettings"] = new JsonObject { ["serviceName"] = Opt("serviceName", Opt("path")) };
        outbound["streamSettings"] = stream;
        return outbound;
    }
}
