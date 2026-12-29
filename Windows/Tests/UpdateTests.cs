using System.Net;
using System.Net.Http;

namespace Veil.Windows.Tests;

internal static class UpdateTests
{
    static void Check(bool state, string scenario)
    {
        if (!state) throw new Exception($"GitHub releases: {scenario}");
    }

    internal static async Task Run()
    {
        using var transport = GitHubReleases.CreateHandler();
        Check(!transport.UseProxy && !transport.UseCookies && !transport.AllowAutoRedirect &&
              transport.Credentials == null && transport.ActivityHeadersPropagator == null, "direct transport");

        var handler = new FakeGitHub();
        using var client = new HttpClient(handler);
        Task<string?> Query(string installed = "1.2.3") => GitHubReleases.CheckAsync(client, installed, default);
        const string prefix = "https://github.com/duxl3ss/Veil-Lite/releases/tag/";
        handler.Location = prefix + "v1.2.10";
        var tag = await Query();
        Check(handler.Count == 1 && tag == "v1.2.10" &&
            GitHubReleases.Page(tag).AbsoluteUri == "https://github.com/duxl3ss/Veil-Lite/releases/tag/v1.2.10",
            "only metadata requested, fixed release page");
        Check(await Query("1.2.10-preview.1+build") == tag, "preview to stable");
        Check(await Query("1.2.10+build") == null && await Query("1.3.0") == null, "no repeats or downgrades");
        foreach (var bad in new[] { "../other", "v2.0.0?x", "v2.0.0/../other", "v2.0.0-beta", "v2.0", "v2.0.0.1",
                                   "v02.0.0", "v2.0.0%0d", "v2.0.0#fragment", "https://other.invalid" })
        {
            handler.Location = prefix + bad;
            Check(await Query() == null, bad);
            try { GitHubReleases.Page(bad); throw new Exception("Invalid release link accepted"); }
            catch (ArgumentException) { }
        }
        foreach (var invalid in new[] { null, "https://other.invalid/release/v2.0.0", "https://github.com/duxl3ss/Veil-Lite/releases",
            "/releases/tag/v2.0.0", "https://github.com/example/other/releases/tag/v2.0.0",
            "https://github.com@other.invalid/duxl3ss/Veil-Lite/releases/tag/v2.0.0" })
        {
            var sent = handler.Count;
            handler.Location = invalid;
            Check(await Query() == null && handler.Count == sent + 1, "No release or untrusted redirect");
        }
        handler.Location = prefix + "v1.2.10";
        handler.Status = HttpStatusCode.OK;
        Check(await Query() == null, "Do not parse a web page");
        handler.Status = HttpStatusCode.Forbidden;
        Check(await Query() == null, "rate limit");
        handler.Status = null;
        Check(await Query() == null, "offline");
        var before = handler.Count;
        Check(await GitHubReleases.CheckAsync(client, "1.2.3", new CancellationToken(true)) == null &&
            handler.Count == before, "cancel before send");
    }

    sealed class FakeGitHub : HttpMessageHandler
    {
        internal int Count;
        internal string? Location;
        internal HttpStatusCode? Status = HttpStatusCode.Found;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            Check(request.Method == HttpMethod.Head && request.Content == null &&
                request.RequestUri?.AbsoluteUri == "https://github.com/duxl3ss/Veil-Lite/releases/latest",
                "fixed endpoint and no payload");
            Check(request.Headers.Count() == 1 && request.Headers.UserAgent.ToString() == "DesktopClient",
                "generic versionless user agent only");
            if (Status == null) throw new HttpRequestException();
            var response = new HttpResponseMessage(Status.Value);
            if (Location != null) response.Headers.Location = new Uri(Location, UriKind.RelativeOrAbsolute);
            return Task.FromResult(response);
        }
    }
}
