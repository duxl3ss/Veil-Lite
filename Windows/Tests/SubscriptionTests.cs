using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Veil.Windows.Tests;

internal static class SubscriptionTests
{
    static void Check(bool state, string test)
    {
        if (!state) throw new Exception($"Subscriptions: {test}");
    }

    internal static async Task Run()
    {
        using var transport = ProfileImport.CreateHandler();
        Check(!transport.UseProxy && !transport.UseCookies && !transport.AllowAutoRedirect &&
            transport.Credentials == null && transport.ActivityHeadersPropagator == null,
            "No proxy, session cookies, redirects, automatic credentials or trace propagation");
        var panel = new Uri("https://panel.invalid/secret%2Fkey?sig=a%2Bb");
        var plain = "http://panel.invalid/secret";
        Check(!ProfileImport.IsSubscription(plain) && !SubscriptionLinks.Valid("veil://add/" + plain) &&
            !ProfileImport.IsSubscription("https://user:password@panel.invalid/"), "HTTPS subscriptions only");
        try
        {
            await ProfileImport.ImportAsync(plain, null, true, default);
            throw new Exception("Insecure URL accepted");
        }
        catch (InvalidDataException) { }
        try
        {
            await ProfileImport.RefreshAsync(new Source("old", "Old", []) { Url = plain }, default);
            throw new Exception("Insecure legacy subscription was refreshed");
        }
        catch (InvalidOperationException) { }

        int calls = 0;
        using var client = new HttpClient(new Handler(request =>
        {
            calls++;
            Check(request.RequestUri?.OriginalString == panel.OriginalString, "Signed URL unchanged");
            Check(!request.Headers.Any() && request.Content == null, "No headers, tokens or body added");
            var ok = new HttpResponseMessage { Content = new StringContent("trojan://demo@one.invalid:443#First") };
            ok.Headers.Add("profile-update-interval", "24");
            ok.Headers.Add("Subscription-Userinfo", "download=990; total=1000; expire=9223372036854775807");
            ok.Headers.Add("Announce", "https://other.invalid/tracking");
            ok.Headers.Add("Set-Cookie", "track=unused");
            return ok;
        }));
        var fetched = await ProfileImport.DownloadAsync(client, panel, "Test", default);
        Check(calls == 1 && fetched.Expiry == null && fetched.Url == panel.OriginalString &&
            fetched.Name == "Test" && fetched.Servers.Count == 1, "Only one request and valid metadata");
        var stored = JsonSerializer.Serialize(fetched);
        Check(!stored.Contains("other.invalid") && !stored.Contains("\"Used\":") && !stored.Contains("\"Total\":") &&
            !stored.Contains("track=unused") && !stored.Contains("profile-update-interval"),
            "Provider quota, announcements, cookies and refresh hints are discarded");
        var old = new Source("old", "Old", []) { Url = panel.AbsoluteUri };
        Check(ProfileImport.MergePreferences(old, old with { Pinned = true }, fetched).Pinned,
            "Changes made during a request are kept");
        var changed = old with { Url = "https://new.invalid" };
        Check(ProfileImport.MergePreferences(old, changed, fetched) == changed, "Ignore stale response");

        foreach (var target in new[] { "https://panel.invalid/new", "https://other.invalid/file", plain })
        {
            int redirects = 0;
            using var moved = new HttpClient(new Handler(_ =>
            {
                redirects++;
                return new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri(target) } };
            }));
            try
            {
                await ProfileImport.DownloadAsync(moved, panel, null, default);
                throw new Exception("Redirect accepted");
            }
            catch (InvalidDataException) { }
            Check(redirects == 1, "No follow-up request");
        }
        try
        {
            await ProfileImport.DownloadAsync(client, panel, null, new CancellationToken(true));
            throw new Exception("Cancellation ignored");
        }
        catch (OperationCanceledException) { }
        Check(calls == 1, "No request on cancellation");
    }

    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }
}
