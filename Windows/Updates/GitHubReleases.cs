using System.Net;
using System.Net.Http;
using System.Reflection;

namespace Veil.Windows;

internal static class GitHubReleases
{
    const string Repository = "duxl3ss/Veil-Lite";
    const string Releases = "https://github.com/" + Repository + "/releases";
    const string TagPrefix = Releases + "/tag/";

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ActivityHeadersPropagator = null,
        MaxResponseDrainSize = 0
    };

    internal static async Task<string?> CheckAsync(CancellationToken token, int? localProxy = null)
    {
        var installed = typeof(GitHubReleases).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var handler = CreateHandler();
        if (localProxy is > 0)
        {
            handler.Proxy = new WebProxy(IPAddress.Loopback.ToString(), localProxy.Value);
            handler.UseProxy = true;
        }
        using var client = new HttpClient(handler);
        return await CheckAsync(client, installed ?? "", token).ConfigureAwait(false);
    }

    internal static async Task<string?> CheckAsync(HttpClient client, string installed, CancellationToken token)
    {
        var parts = installed.Split('+', 2)[0].Split('-', 2);
        if (token.IsCancellationRequested || ParseTag(parts[0]) is not { } current) return null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            // GitHub redirects the latest-release permalink to a tag, or to the
            // release list when empty. Read headers only, never follow the redirect.
            using var request = new HttpRequestMessage(HttpMethod.Head, Releases + "/latest");
            request.Headers.UserAgent.ParseAdd("DesktopClient");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                limit.Token).ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect)
                || response.Headers.Location?.OriginalString is not { } location
                || !location.StartsWith(TagPrefix, StringComparison.Ordinal)) return null;
            string value = location[TagPrefix.Length..];
            if (limit.IsCancellationRequested || ParseTag(value) is not { } latest) return null;
            // A stable release supersedes a preview with the same numeric version.
            return latest > current || (latest == current && parts.Length == 2) ? value : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or FormatException)
        {
            return null;
        }
    }

    static Version? ParseTag(string tag)
    {
        if (tag.Length is < 5 or > 33) return null;
        string number = tag.StartsWith('v') ? tag[1..] : tag;
        return Version.TryParse(number, out var version) && version.Build >= 0 &&
            version.Revision < 0 && version.ToString() == number ? version : null;
    }

    internal static Uri Page(string tag)
    {
        if (ParseTag(tag) == null) throw new ArgumentException("Invalid release tag", nameof(tag));
        return new Uri(TagPrefix + tag);
    }
}
