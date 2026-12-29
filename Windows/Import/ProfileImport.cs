using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public static class ProfileImport
{
    private const int MaxBody = 16 * 1024 * 1024;
    private const string DeepLink = "veil://add/";
    internal const string InvalidUrl = "Нужен адрес подписки HTTPS без логина и пароля.";
    private static readonly HttpClient Client = new(CreateHandler());

    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ActivityHeadersPropagator = null
    };

    public static bool IsSubscription(string text) => SubscriptionUrl(text, out bool selected) != null && selected;

    // Show the actual destination even for an encoded URL or a browser deep link.
    internal static Uri? SubscriptionUrl(string text, out bool selected)
    {
        selected = false;
        if (text.Length > 65536) return null;
        var input = ProfileParser.Unwrap(text);
        if (!TryUrl(input, out var url)) return null;
        selected = input.StartsWith(DeepLink, StringComparison.OrdinalIgnoreCase)
            || !ProfileParser.LooksLikeHttpProxy(input, url);
        return url;
    }

    public static string Export(Server server) => server.Profile;

    public static async Task<Source> ImportAsync(string text, string? name, bool asSubscription,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (text.Length > MaxBody || Encoding.UTF8.GetByteCount(text) > MaxBody)
            throw new InvalidDataException(L("Слишком большой профиль. Максимум 16 МБ."));
        var input = ProfileParser.Unwrap(text);
        var title = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (asSubscription)
        {
            if (!TryUrl(input, out var url)) throw new InvalidDataException(L(InvalidUrl));
            return await DownloadAsync(Client, url, title, token).ConfigureAwait(false);
        }

        var servers = await Task.Run(() => ProfileParser.Parse(input, true, token), token)
            .ConfigureAwait(false);
        if (title != null && servers.Count == 1) servers[0] = servers[0] with { Name = title };
        return new Source(Guid.NewGuid().ToString("N"), title ?? "Мои серверы", servers);
    }

    public static async Task<Source> RefreshAsync(Source source, CancellationToken token)
    {
        if (source.Url == null || !TryUrl(source.Url, out var url))
            throw new InvalidOperationException(L("У этого источника нет адреса подписки."));
        var update = await DownloadAsync(Client, url, source.Name, token).ConfigureAwait(false);
        return Reconcile(source, update);
    }

    // Reconcile already applied the preferences from the request snapshot. Reapply
    // local edits by stable ID only when the user changed a row during the request.
    internal static Source MergePreferences(Source requested, Source latest, Source updated)
    {
        if (latest.Url != requested.Url) return latest;
        var servers = updated.Servers;
        if (!requested.Servers.SequenceEqual(latest.Servers))
        {
            var live = latest.Servers.ToDictionary(server => server.Id);
            servers = servers.Select(server => live.TryGetValue(server.Id, out var saved)
                ? ApplyPreferences(server, saved) : server).ToList();
        }
        return updated with { Pinned = latest.Pinned, Name = latest.Name, Servers = servers };
    }

    static Server ApplyPreferences(Server incoming, Server saved) => incoming with
    {
        Id = saved.Id,
        Tags = saved.Tags,
        Alias = saved.Alias,
        Pinned = saved.Pinned,
        Hidden = saved.Hidden
    };

    // Two passes, in provider order, as in NodeReconciler. Match every stable endpoint
    // before matching moved endpoints by name. Never give one id to two new entries.
    internal static Source Reconcile(Source previous, Source update)
    {
        if (update.Servers.Count == 0) throw new InvalidDataException(L("Подписка не содержит серверов."));
        var result = new List<Server>(update.Servers);
        var claimed = new HashSet<string>();
        var matched = new bool[result.Count];
        Match(ProfileParser.Identity);
        Match(server => server.Name);
        return update with { Id = previous.Id, Servers = result, Pinned = previous.Pinned };

        void Match(Func<Server, string> key)
        {
            var available = previous.Servers.Where(s => !claimed.Contains(s.Id))
                .GroupBy(key).ToDictionary(g => g.Key, g => new Queue<Server>(g));
            for (int i = 0; i < result.Count; ++i)
            {
                if (matched[i] || !available.TryGetValue(key(result[i]), out var remaining) ||
                    !remaining.TryDequeue(out var old)) continue;
                matched[i] = true;
                claimed.Add(old.Id);
                result[i] = ApplyPreferences(result[i], old);
            }
        }
    }

    private static bool TryUrl(string text, out Uri url)
    {
        url = null!;
        if (text.StartsWith(DeepLink, StringComparison.OrdinalIgnoreCase))
        {
            text = text[DeepLink.Length..];
            // A literal URL may contain a signed, already escaped path. Decode only wrappers.
            if (!text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                text = Uri.UnescapeDataString(text);
        }
        if (text.Length > 65535 || text.Any(c => c == '\\' || char.IsControl(c) || char.IsWhiteSpace(c)) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var parsed) || parsed.Scheme != "https"
            || parsed.Host.Length == 0 || parsed.UserInfo.Length != 0 ||
            text.Split("://", 2)[^1].Split('/', '?', '#')[0].Contains('@')) return false;
        url = parsed;
        return true;
    }

    internal static async Task<Source> DownloadAsync(HttpClient client, Uri url, string? title, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            // One GET to the confirmed provider. Never retry under a different client identity.
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
                throw new InvalidDataException(L("Недопустимое перенаправление подписки."));
            if (!response.IsSuccessStatusCode)
                throw new InvalidDataException(F("Сервер подписки ответил HTTP {0}.", (int)response.StatusCode));
            if (response.Content.Headers.ContentLength > MaxBody)
                throw new InvalidDataException(L("Размер подписки превышает 16 МБ."));
            await response.Content.LoadIntoBufferAsync(MaxBody, timeout.Token).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
            string body;
            try { body = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { body = Encoding.Latin1.GetString(bytes); }
            var profiles = ProfileParser.Parse(ProfileParser.Unwrap(body), false, token);
            string? Header(string key) => response.Headers.TryGetValues(key, out var values)
                ? values.FirstOrDefault()?.Trim() : null;
            return new Source(Guid.NewGuid().ToString("N"),
                title ?? DecodeHeader(Header("profile-title")) ?? url.IdnHost, profiles)
            {
                Url = url.OriginalString,
                Expiry = Expiry(Header("subscription-userinfo"))
            };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new InvalidDataException(L("Сервер подписки не ответил вовремя."));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException)
        {
            token.ThrowIfCancellationRequested();
            throw new InvalidDataException(L("Не удалось получить подписку. Проверьте адрес и сеть."));
        }
    }

    private static string? DecodeHeader(string? header)
    {
        if (header?.StartsWith("base64:", StringComparison.OrdinalIgnoreCase) == true)
            header = ProfileParser.Decode(header[7..]);
        return string.IsNullOrWhiteSpace(header) ? null : ProfileParser.Label(header);
    }

    private static DateTimeOffset? Expiry(string? header)
    {
        if (header == null) return null;
        foreach (var part in header.Split(';'))
        {
            var pair = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (pair.Length == 2 && pair[0].Equals("expire", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) &&
                seconds is > 0 and <= 253402300799)
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        return null;
    }
}
