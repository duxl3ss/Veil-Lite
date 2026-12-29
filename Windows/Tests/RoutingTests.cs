using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows.Tests;

internal static class RoutingTests
{
    internal static void Run()
    {
        static void Check(bool success, string scenario)
        {
            if (!success) throw new InvalidOperationException($"Routing test failed: {scenario}");
        }
        var lib = Library.Preview();
        var rows = lib.Sources[0].Servers;
        var s = lib.Routing;
        var defaults = new JsonObject();
        var defaultRoot = new JsonObject();
        RoutingConfig.Apply(defaults, defaultRoot, new Library());
        Check(defaultRoot.Count == 0 && defaults["routingRules"]!.AsArray().Count == 0 &&
            defaults["dns"]!.AsArray().Count == 0 && !defaults["fakeDns"]!.GetValue<bool>(),
            "Default plan has no public resolvers, remote assets, direct exceptions or probes");
        var customDns = Preferences.Edit(lib);
        customDns.Routing.DnsEnabled = true;
        Check(RoutingConfig.Validate(customDns) != null, "Reject empty custom DNS");
        customDns.Routing.Resolvers.Add(new() { Name = "Private", Host = "dns.example.test" });
        Check(RoutingConfig.Validate(customDns) == null && Preferences.NetworkChanged(customDns, lib)
            && !lib.Routing.DnsEnabled && lib.Routing.Resolvers.Count == 0, "Reconnect on user DNS change");
        s.Preset = "bypassLAN";
        rows[0] = rows[0] with { Protocol = "socks", Profile = "socks://127.0.0.1:1080#NL", Tags = ["Work"] };
        rows[1] = rows[1] with { Protocol = "socks", Profile = "socks://127.0.0.1:1081#DE", Tags = ["work"] };
        var apps = new RouteRule { Name = "App", Processes = [@"C:\Program Files\Veil\client.exe"], Source = true, Port = "123,:1024,5000:" };
        var domains = new RouteRule { Name = "Site", Domains = ["example.test", "full:name.test"], Network = "tcp", Target = "block" };
        s.Rules = [apps, domains, new() { Enabled = false }];
        var ordered = RoutingConfig.Ordered(s).ToList();
        Check(ordered.Count == 3 && ordered[0] == domains && ordered[1].Target == "direct" && ordered[2] == apps, "Guard precedence");
        var fields = RoutingConfig.Match(apps);
        Check(fields["sourcePort"]?.ToString() == "123,1-1024,5000-65535"
              && fields["processName"]?[0]?.ToString() == "client.exe", "Ports and executable matching");
        foreach (var bad in new[] { "0", "80,65536", ":", "12-1", "-43", "abc", "1:2:3" })
            Check(RoutingConfig.Ports(bad) == null, "Reject malformed port");
        s.Preset = "bypassRussia";
        s.BlockAds = true;
        Check(RoutingConfig.Ordered(s).Select(r => r.Target).SequenceEqual(["block", "block", "direct", "proxy", "direct", "direct"]),
            "Country and ads order");
        s.BlockAds = false;
        s.Preset = "custom";
        var group = new RouteGroup { Name = "Work", Countries = ["NL", "DE"], Tags = ["WORK"], Automatic = true, Balance = true };
        s.Groups.Add(group);
        Check(group.Resolve(lib).Length == 2, "Dynamic group");
        rows[1] = rows[1] with { Alias = "Work", Tags = [] };
        Check(group.Resolve(lib).Length == 1, "Manual labels only");
        lib.General.AutoTags = true;
        Check(group.Resolve(lib).Length == 2, "Automatic group can match a derived label");
        rows[1] = rows[1] with { Hidden = true };
        Check(group.Resolve(lib).Single().Id == "NL", "Hidden group member");
        rows[1] = rows[1] with { Hidden = false };
        apps.Target = domains.Target = "grp-" + group.Id;
        s.DnsEnabled = true;
        s.Resolvers = [new() { Name = "Test", Host = "dns.example.test", Protocol = "https" },
            new() { Name = "Office", Host = "2001:db8::1", Protocol = "tls", Port = "853" }];
        s.FakeDns = true;
        var root = new JsonObject();
        var options = new JsonObject();
        RoutingConfig.Apply(options, root, lib);
        Check(root["shared_outbounds"]?.AsArray().Count == 2 && root["shared_balancers"]?.AsArray().Count == 1, "Deduplicate named outbounds");
        Check((string?)root["shared_balancers"]?[0]?["strategy"]?["type"] == "roundRobin" &&
            RoutingConfig.Strategies.SequenceEqual(["roundRobin", "random"]), "Only passive balancing");
        Check(options["dns"]?[0]?.ToString() == "https://dns.example.test/dns-query"
            && options["dns"]?[1]?.ToString() == "tls://[2001:db8::1]:853", "DNS serialization");
        Check(options["routingRules"]?[0]?["domain"]?[0]?.ToString() == "domain:example.test"
            && options["routingRules"]?[0]?["network"]?.ToString() == "tcp", "Keep matchers together");
        group.Balance = false;
        group.Selected = "DE";
        s.DnsEnabled = false;
        var restored = JsonSerializer.Deserialize<Library>(JsonSerializer.Serialize(lib))!;
        RoutingConfig.Apply(options, new(), restored);
        Check(options["routingRules"]?[0]?["outboundTag"]?.ToString() == "srv-DE"
            && options["dns"]?.AsArray().Count == 0 && options["fakeDns"]?.GetValue<bool>() == false, "Saved manual selection and disabled DNS");
        s.Groups.Clear();
        Check(RoutingConfig.Validate(lib) != null, "No silent fallback for a missing group");
        var imported = rows[0] with { Profile = """
            {"outbounds":[
                {"tag":"direct","protocol":"socks","settings":{"servers":[{"address":"127.0.0.1","port":1080}]}},
                {"tag":"proxy","protocol":"socks","settings":{"servers":[{"address":"other.invalid","port":1081}]}}
            ],"dns":{"servers":["dns.invalid"]},"routing":{"rules":[{"outboundTag":"direct"}]},
            "stats":{},"burstObservatory":{"probeURL":"https://probe.invalid/"},"observatory":{},
            "rule_set":[{"type":"remote","url":"https://rules.invalid/set"}]}
            """ };
        foreach (bool shared in new[] { false, true })
        {
            var cfg = VpnEngine.ConnectionProfile(imported, null, null, shared, false).AsObject();
            var exits = cfg["outbounds"]!.AsArray();
            Check(cfg.Count == 1 && exits.Count == 3 && !cfg.ToJsonString().Contains(".invalid") &&
                (string?)exits[0]?["tag"] == "proxy" &&
                (string?)exits[0]?["settings"]?["servers"]?[0]?["address"] == "127.0.0.1",
                "Only the selected server reaches the engine");
        }
        foreach (string profile in new[]
        {
            """{"outbounds":[{"protocol":"socks","streamSettings":{"sockopt":{"DialerProxy":"relay"}}}]}""",
            """{"outbounds":[{"protocol":"socks","proxySettings":{"tag":"relay"}}]}""",
            """{"outbounds":[{"type":"socks","detour":"relay"}]}"""
        })
        {
            try
            {
                VpnEngine.Profile(imported with { Profile = profile }, null, null, false);
                throw new InvalidOperationException("Unsupported provider chain was bypassed");
            }
            catch (EngineFailure) { }
        }

        string previous = Strings.Current;
        var culture = CultureInfo.CurrentUICulture;
        var inherited = CultureInfo.DefaultThreadCurrentUICulture;
        try
        {
            Strings.Set("en");
            var presets = SettingsWindow.QuickRoutes();
            Check(presets.All(r => !string.IsNullOrEmpty(r.QuickRoute)) &&
                presets.Select(r => r.QuickRoute).Distinct().Count() == presets.Length, "Quick rule identities");
            var preset = presets.Single(r => r.QuickRoute == "ai");
            string customName = preset.DisplayName;
            var routes = new RoutingSettings { Rules = [new() { Name = customName }, new() { Name = preset.Name }] };
            Check(routes.FindQuickRule(preset) == null, "Custom labels cannot select a quick rule");
            routes.Rules.Add(preset);
            string saved = JsonSerializer.Serialize(routes);
            Strings.Set("ja");
            routes = JsonSerializer.Deserialize<RoutingSettings>(saved)!;
            var choice = SettingsWindow.QuickRoutes().Single(r => r.QuickRoute == "ai");
            var selected = routes.FindQuickRule(choice);
            Check(selected != null && selected.Id == preset.Id && selected.DisplayName == choice.DisplayName &&
                selected.DisplayName != customName, "Quick rule follows language and survives reload");
            Check(JsonSerializer.Serialize(routes) == saved, "Language change leaves stored rules untouched");
            selected!.Rename(customName);
            Check(routes.FindQuickRule(choice) == null && selected.DisplayName == customName &&
                routes.Rules[0].DisplayName == customName && routes.Rules[1].DisplayName == preset.Name,
                "Renamed and handwritten rules keep their original names");
        }
        finally
        {
            Strings.Set(previous);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = inherited;
        }
    }
}
