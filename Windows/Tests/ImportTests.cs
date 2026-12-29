using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Veil.Windows.Tests;

public static class ImportTests
{
    private static void Check(bool success, string scenario)
    {
        if (!success) throw new Exception($"Import failed: {scenario}");
    }

    private static string B64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));
    private static Task<Source> Parse(string text) => ProfileImport.ImportAsync(text, null, false, default);
    private static readonly Uri Panel = new("https://panel.invalid/subscription");

    public static async Task Run()
    {
        const string vless = "vless://11111111-2222-4333-8444-555555555555@a.invalid:443?security=tls#🇳🇱%20Амстердам";
        const string trojan = "trojan://sample@b.invalid:443#Paris";
        const string vmess = """{"v":"2","ps":"London","add":"c.invalid","port":"443","id":"11111111-2222-4333-8444-555555555555"}""";
        string[] links = [
            vless, "vmess://" + B64(vmess), trojan, "ss://" + B64("aes-256-gcm:sample") + "@d.invalid:443",
            "hy2://sample@e.invalid:443", "tuic://11111111-2222-4333-8444-555555555555:pass@f.invalid:443",
            "anytls://sample@g.invalid:443", "wg://sample@h.invalid:51820?publickey=sample&address=10.10.1.1",
            "socks5://[::1]:1080", "https://i.invalid:8443"
        ];
        var source = await Parse(B64(string.Join("\r\n", links) + "\nunsupported://skip"));
        Check(source.Servers.Select(ProfileImport.Export).SequenceEqual(links), "ten protocols, exact link export");
        Check(source.Servers[0] is { Country: "NL", Name: "Амстердам" }, "unicode flag and name");
        Check(source.Servers[1].Name == "London", "VMess name");
        Check(ProfileParser.Endpoint(source.Servers[1]) == ("c.invalid", 443) &&
            ProfileParser.Endpoint(source.Servers[8]) == ("::1", 1080), "direct VMess and IPv6 endpoints");
        Check(ProfileParser.Endpoint(source.Servers[0] with { Profile = "{" }) == null, "malformed endpoint");
        Check((await Parse("ss://" + B64("aes-128-gcm:pass@host.invalid:1111"))).Servers.Count == 1, "legacy SS");
        Check((await Parse("[Interface]\nPrivateKey = sample\nAddress = 10.1.0.2/32\n[Peer]\n" +
            "PublicKey = sample\nEndpoint = [::1]:51820")).Servers.Single().Protocol == "WireGuard", "wg-quick");
        Check(ProfileImport.IsSubscription("https://panel.invalid/sub/a%2Fb?lang=ru"), "subscription");
        Check(ProfileImport.IsSubscription("veil://add/" + Uri.EscapeDataString(Panel.ToString())), "deep link");
        string link = "veil://add/" + Uri.EscapeDataString(Panel.AbsoluteUri);
        Check(SubscriptionLinks.Valid(link) && !SubscriptionLinks.Valid("veil://disconnect") &&
            !SubscriptionLinks.Valid("veil://add/file:///C:/bad") && !SubscriptionLinks.Valid(link + "\" --preview") &&
            !SubscriptionLinks.Valid(link + new string('a', 16384)), "Only allow subscription confirmation");
        using (var limit = new CancellationTokenSource(6500))
        {
            string pipe = "Veil.Link.Test." + Guid.NewGuid().ToString("N");
            string? received = null;
            var listen = SubscriptionLinks.Listen(pipe, input => received = input, limit.Token);
            await SubscriptionLinks.Send(pipe, link);
            limit.Cancel();
            await listen;
            Check(link == received, "URI delivery to running instance");
        }
        Check(ProfileImport.IsSubscription(B64(Panel.ToString())), "base64 URL");
        Check(ProfileImport.SubscriptionUrl(link, out var selected) == Panel && selected,
            "destination disclosed before loading a browser link");
        Check(!ProfileImport.IsSubscription("veil://add/file:///C:/bad") &&
            !ProfileImport.IsSubscription("veil://add/https://a:b@panel.invalid/") &&
            !ProfileImport.IsSubscription("veil://add/https://invalid/\nabc") &&
            !ProfileImport.IsSubscription("https://box.invalid:8443") &&
            !ProfileImport.IsSubscription("https://box.invalid/sub\n" + vless), "reject ambiguous input");

        const string xray = """
            {"remarks":"Tokyo","outbounds":[{"protocol":"vless","settings":{"vnext":[{"address":"x.invalid","port":443}]}},
            {"protocol":"trojan","settings":{"servers":[{"address":"y.invalid","port":443}]}}],
            "routing":{"rules":[]},"dns":{"servers":["127.0.0.1"]}}
            """;
        var japanese = (await Parse(B64(xray))).Servers.Single();
        Check(japanese.Name == "Tokyo" && japanese.Profile == xray, "preserve Xray routing and alternates");
        Check(ProfileParser.Endpoint(japanese) == ("x.invalid", 443), "selected Xray endpoint");
        Check((await Parse("[" + xray + "," + xray + "]")).Servers.Count == 2, "Xray config list");
        var sb = await Parse("""
            {"outbounds":[{"type":"direct"},{"type":"trojan","tag":"Spain","server":"one.invalid","server_port":1010},
            {"type":"hysteria2","tag":"France","server":"two.invalid","server_port":2020}]}
            """);
        Check(sb.Servers.Count == 2 && sb.Servers[1].Name == "France", "sing-box selection");
        Check(ProfileParser.Endpoint(sb.Servers[1]) == ("two.invalid", 2020), "selected sing-box endpoint");
        using var config = JsonDocument.Parse(sb.Servers[1].Profile);
        Check(config.RootElement.GetProperty("outbounds")[0].GetProperty("server").GetString() == "two.invalid",
            "selected endpoint");
        var wireguard = await Parse("""
            {"endpoints":[{"type":"wireguard","tag":"WG","peers":[{"address":"example.invalid","port":51820}]}]}
            """);
        Check(wireguard.Servers.Single().Profile.Contains("\"outbounds\""), "WireGuard endpoint conversion");

        var old = await Parse(vless + "\n" + trojan);
        old.Servers[0] = old.Servers[0] with { Pinned = true, Alias = "Home", Tags = ["one"], Hidden = true };
        var changed = await Parse("trojan://sample@new.invalid:443#Paris\n" + vless.Replace("Амстердам", "AMS") + "\n" + vless);
        var refreshed = ProfileImport.Reconcile(old, changed);
        Check(refreshed.Id == old.Id && refreshed.Servers[0].Id == old.Servers[1].Id, "moved, reordered");
        Check(refreshed.Servers[1].Id == old.Servers[0].Id && refreshed.Servers[1] is
        { Pinned: true, Alias: "Home", Hidden: true, Tags: ["one"], Name: "AMS" }, "annotations");
        Check(refreshed.Servers.Select(s => s.Id).Distinct().Count() == 3, "one claim per refresh");

        int requests = 0;
        using var panel = new HttpClient(new Handler(request =>
        {
            ++requests;
            Check(request.RequestUri == Panel && request.Method == HttpMethod.Get &&
                request.Content == null && !request.Headers.Any(), "bare GET to the requested provider");
            var response = new HttpResponseMessage { Content = new StringContent(trojan) };
            response.Headers.Add("profile-title", "base64:" + B64("Тест"));
            response.Headers.Add("Announce", "Hi");
            response.Headers.Add("Subscription-Userinfo", "download=20; upload=7; total=100; expire=1800000000");
            return response;
        }));
        var sub = await ProfileImport.DownloadAsync(panel, Panel, null, default);
        Check(requests == 1 && sub.Name == "Тест" &&
            sub.Expiry?.ToUnixTimeSeconds() == 1800000000 && sub.Servers.Single().Name == "Paris",
            "one download, title and expiry");
        try { await Parse("not a profile"); throw new Exception("Empty import accepted"); }
        catch (InvalidDataException) { }
        try
        {
            await ProfileImport.ImportAsync(vless, null, false, new CancellationToken(true));
            throw new Exception("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }
}
