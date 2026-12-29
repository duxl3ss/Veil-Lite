using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows;

internal readonly record struct LatencySample(int? Milliseconds, PingMode Mode);

public sealed partial class VpnEngine
{
    private readonly ISystemProxy proxy;
    private readonly SemaphoreSlim gate = new(1);
    private Session? session;

    public event Action<string>? Faulted;
    public Server? Entry { get; set; }
    public int Mtu { get; set; } = 1500;
    public bool Ipv4Only { get; set; }

    public VpnEngine() : this(new WinInetProxy()) { }
    internal VpnEngine(ISystemProxy proxy) => this.proxy = proxy;
    internal int? ActivePort => session?.Port;
    internal int? ProcessId => session?.Child.Id;

    private sealed record Settings(bool Tun, Server? Entry, TunnelPreferences? Tunnel, bool RusDirect, string BaseConfig);
    private sealed record Session(ICoreSession Child, HttpClient Control, Settings Settings,
        Dictionary<string, string> Profiles, int Port);

    public async Task RecoverAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { if (session is null) await Task.Run(Restore).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    public async Task ConnectAsync(IReadOnlyList<Server> servers, Server target, bool tun, CancellationToken token)
    {
        if (ValidationError(target, tun, Entry) is { } error) throw new EngineFailure(error);
        var snapshot = servers.ToArray();
        var plan = CapturePlan();
        bool configured = tunnel != null;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(tun ? 30 : 12));
            await Task.Run(() => Connect(snapshot, target, Prepare(plan, tun, configured), timeout.Token)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            await Stop().ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            // The core and JSON parser can include credentials in exception text.
            if (e is EngineFailure) throw;
            throw new EngineFailure(e is OperationCanceledException ? "Сервер не ответил вовремя." :
                "Не удалось запустить Veil Core. Проверьте конфигурацию сервера и повторите попытку.");
        }
        finally { gate.Release(); }
    }

    internal static string? ValidationError(Server target, bool tun, Server? entry)
    {
        if (string.IsNullOrWhiteSpace(target.Profile)) return "Добавьте действующий сервер.";
        if (tun && !TunnelManager.Elevated && TunnelManager.State != TunnelState.Running)
            return TunnelManager.SetupHint;
        if (entry != null)
        {
            if (target.Id == entry.Id) return "Серверы входа и выхода должны отличаться.";
            if (!SupportsExit(target))
                return "Этот протокол нельзя использовать для выхода из цепочки.";
        }
        return null;
    }

    private async Task Connect(Server[] servers, Server target, Settings settings, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (session is { } live && live.Settings == settings && !live.Child.HasExited &&
            live.Profiles.GetValueOrDefault(target.Id) == target.Profile)
        {
            try
            {
                using var content = new StringContent(JsonSerializer.Serialize(new { name = target.Id }), Encoding.UTF8, "application/json");
                using var response = await live.Control.PutAsync("proxies/proxy", content, token);
                if (response.IsSuccessStatusCode && await IsActive(live, target.Id, token)) return;
            }
            catch (HttpRequestException) { /* Restart if the previous selector is no longer reachable. */ }
        }

        var cfg = JsonNode.Parse(settings.BaseConfig)!.AsObject();
        var payloads = new JsonObject();
        bool shared = cfg.ContainsKey("shared_outbounds");
        var profiles = new Dictionary<string, string>();
        foreach (var server in servers.Append(target))
        {
            token.ThrowIfCancellationRequested();
            if (server.Id == settings.Entry?.Id || string.IsNullOrWhiteSpace(server.Profile)) continue;
            if ((server.Id == target.Id && server != target) || profiles.ContainsKey(server.Id)) continue;
            try
            {
                payloads[server.Id] = ConnectionProfile(server, settings.Entry, settings.Tunnel, shared, settings.RusDirect);
                profiles[server.Id] = server.Profile;
            }
            // An unsupported secondary profile must not prevent use of the target.
            catch (EngineFailure) when (server.Id != target.Id) { }
        }
        await Stop();

        int proxyPort, controlPort;
        using (var a = new TcpListener(IPAddress.Loopback, 0))
        using (var b = new TcpListener(IPAddress.Loopback, 0))
        {
            if (settings.Tunnel == null) a.Start();
            proxyPort = settings.Tunnel?.HttpPort ?? (settings.Tun ? 0 : ((IPEndPoint)a.LocalEndpoint).Port);
            do
            {
                b.Start();
                controlPort = ((IPEndPoint)b.LocalEndpoint).Port;
                b.Stop();
            }
            while (controlPort == proxyPort || controlPort == settings.Tunnel?.SocksPort);
        }
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        string address = $"127.0.0.1:{controlPort}";
        cfg["http_port"] = proxyPort;
        cfg["active"] = target.Id;
        cfg["control"] = new JsonObject { ["listen"] = address, ["secret"] = secret };
        cfg["profiles"] = payloads;
        ICoreSession child = settings.Tun && !TunnelManager.Elevated
            ? await TunnelClient.Start(cfg, token)
            : await CoreChild.Start(JsonSerializer.SerializeToUtf8Bytes(cfg), settings.Tun, token);
        var control = new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null })
        {
            BaseAddress = new Uri($"http://{address}/"),
            DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", secret) },
            Timeout = Timeout.InfiniteTimeSpan
        };
        var next = new Session(child, control, settings, profiles, proxyPort);
        session = next;
        _ = OnExit(next);
        while (!child.HasExited)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                // A connect issued before bind can wait for Windows TCP retries even
                // when the local listener is already ready. Bound each health probe
                // separately and keep the overall startup and cancellation deadlines.
                using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
                probe.CancelAfter(TimeSpan.FromMilliseconds(125));
                if (await IsActive(next, target.Id, probe.Token))
                {
                    if (!settings.Tun) proxy.Apply(proxyPort);
                    token.ThrowIfCancellationRequested();
                    if (!child.HasExited) return;
                }
            }
            catch (HttpRequestException) { /* loopback listener not ready */ }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { /* retry startup probe */ }
            await Task.Delay(25, token);
        }
        throw new EngineFailure(settings.Tun ? "Не удалось запустить туннель. Проверьте Wintun и сервер." :
            "Veil Core не запустился. Проверьте локальные порты, настройки сервера и цепочки.");
    }

    private static async Task<bool> IsActive(Session live, string id, CancellationToken token)
    {
        using var response = await live.Control.GetAsync("health", token);
        if (!response.IsSuccessStatusCode) return false;
        using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        return data.RootElement.GetProperty("active").GetString() == id && data.RootElement.GetProperty("ok").GetBoolean();
    }

    private async Task OnExit(Session watched)
    {
        await watched.Child.Exited;
        await gate.WaitAsync();
        string reason = watched.Settings.Tun
            ? "Туннель завершился неожиданно. Проверьте DNS и повторно включите и отключите TUN."
            : "Veil Core остановлен. Подключение прервано.";
        try
        {
            if (session != watched) return;
            await Stop();
        }
        catch (EngineFailure e) { reason = e.Message; }
        finally { gate.Release(); }
        Faulted?.Invoke(reason);
    }

    public async Task DisconnectAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { await Task.Run(Stop).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private async Task Stop()
    {
        var old = session;
        session = null;
        try { if (old?.Settings.Tun != true) Restore(); }
        finally
        {
            if (old != null)
            {
                old.Control.Dispose();
                await old.Child.DisposeAsync();
            }
        }
    }

    private void Restore()
    {
        try { proxy.Restore(); }
        catch { throw new EngineFailure("Не удалось восстановить системный прокси. Проверьте параметры сети Windows."); }
    }

    // The UI limits concurrency and starts probes only on explicit request.
    public async Task<int?> PingAsync(Server server, CancellationToken token) =>
        (await MeasureLatencyAsync(server, token).ConfigureAwait(false)).Milliseconds;

    internal async Task<LatencySample> MeasureLatencyAsync(Server server, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (ProfileParser.Endpoint(server, out bool datagram) is not { } target) return new(null, pingMode);
        // A TCP handshake is not a valid test of a UDP listener. Measure its host
        // instead, without sending a VPN credential or probing unrelated ports.
        var method = datagram ? PingMode.Icmp : pingMode;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        var limit = TimeSpan.FromSeconds(4);
        timeout.CancelAfter(limit);
        try
        {
            if (method == PingMode.Icmp)
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(target.Host, limit, cancellationToken: timeout.Token).ConfigureAwait(false);
                return new(reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : null, method);
            }
            using var client = new TcpClient();
            long start = Stopwatch.GetTimestamp();
            await client.ConnectAsync(target.Host, target.Port, timeout.Token).ConfigureAwait(false);
            return new((int)Stopwatch.GetElapsedTime(start).TotalMilliseconds, method);
        }
        catch (Exception ex) when (ex is SocketException or PingException or OperationCanceledException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            return new(null, method);
        }
    }
}
