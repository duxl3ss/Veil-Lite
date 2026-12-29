using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows.Tests;

internal static class TunnelServiceTests
{
    private sealed class Child : ICoreSession
    {
        public int Id => 119;
        public TaskCompletionSource Exit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Exited => Exit.Task;
        public bool Stopped;
        public ValueTask DisposeAsync()
        {
            Stopped = true;
            Exit.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private static JsonObject Config() => new()
    {
        ["active"] = "mock", ["profiles"] = new JsonObject { ["mock"] = new JsonArray("test") },
        ["tun"] = new JsonObject { ["enabled"] = true, ["mtu"] = 1450, ["ipv4_only"] = false },
        ["options"] = new JsonObject { ["debugLog"] = false }, ["log_level"] = "none",
        ["socks_port"] = 10808, ["http_port"] = 10809,
        ["control"] = new JsonObject { ["listen"] = "127.0.0.1:49152", ["secret"] = new string('A', 64) }
    };

    static void Check(bool success, string reason)
    {
        if (!success) throw new Exception(reason);
    }

    internal static async Task Run()
    {
        Check(File.Exists(Path.Combine(AppContext.BaseDirectory, TunnelManager.Exe)), "Tunnel host packaged");
        Check(Enum.IsDefined(TunnelManager.State), "SCM read");
        foreach (Action<JsonObject> change in new Action<JsonObject>[]
        {
            x => x["log_level"] = "debug", x => x["options"]!["debugLog"] = true,
            x => x["exe"] = "other", x => x["geo_dir"] = "C:/users/else",
            x => x["tun"]!["enabled"] = false, x => x["tun"]!["mtu"] = 20,
            x => x["control"]!["listen"] = "0.0.0.0:1024", x => x["control"]!["secret"] = "bad",
            x => x["options"]!["command"] = "other", x => x["socks_port"] = 1,
            x => x["http_port"] = 10808, x => x["profiles"] = new JsonObject()
        })
        {
            var config = Config();
            change(config);
            try { TunnelServer.Validate(JsonSerializer.SerializeToUtf8Bytes(config)); }
            catch (InvalidDataException) { continue; }
            throw new Exception("Invalid TUN input accepted");
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var token = limit.Token;
        string name = "Veil-test-" + Guid.NewGuid().ToString("N");
        using var server = TunnelServer.Create(name, TunnelManager.Account);
        // Reject untrusted PID before sending a single configuration byte.
        var connected = server.WaitForConnectionAsync(token);
        bool rejected = false;
        try { await TunnelClient.Connect(name, () => -1, Config(), "", token); }
        catch (EngineFailure) { rejected = true; }
        await connected;
        Check(rejected && await server.ReadAsync(new byte[1], token) == 0, "Unauthenticated service");
        server.Disconnect();

        // Use the actual named pipe, protocol and ownership checks, without installing a service
        // or launching a network adapter. Simulate normal shutdown, app loss and early core exit.
        foreach (int scenario in new[] { 0, 1, 2, 3 })
        {
            var child = new Child();
            string? stage = null;
            var config = Config();
            string? assets = null;
            if (scenario == 3)
            {
                assets = Directory.CreateTempSubdirectory("Veil-geo-test-").FullName;
                var file = new byte[65536];
                file[0] = 10;
                foreach (string key in TunnelServer.Assets) File.WriteAllBytes(Path.Combine(assets, key), file);
                config["geo_dir"] = assets;
            }
            async Task Accept()
            {
                await server.WaitForConnectionAsync(token);
                try
                {
                    await TunnelServer.Serve(server, (data, _) =>
                    {
                        var parsed = JsonNode.Parse(data)!;
                        Check((string?)parsed["log_level"] == "none" && (string?)parsed["active"] == "mock", "Tunnel config transfer");
                        stage = (string?)parsed["geo_dir"];
                        if (assets != null)
                            Check(stage != null && stage != assets &&
                                File.ReadAllBytes(Path.Combine(stage, "geoip.dat")).Length == 65536, "Safe Geo transfer");
                        return Task.FromResult<ICoreSession>(child);
                    }, token);
                }
                finally { server.Disconnect(); }
            }
            var serve = Accept();
            if (scenario == 1)
            {
                using var app = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
                await app.ConnectAsync(token);
                var bytes = JsonSerializer.SerializeToUtf8Bytes(config);
                await app.WriteAsync(BitConverter.GetBytes(bytes.Length), token);
                await app.WriteAsync(bytes, token);
                await app.ReadExactlyAsync(new byte[4], token);
            }
            else
            {
                var app = await TunnelClient.Connect(name, () => Environment.ProcessId, config, assets ?? "", token);
                Check(app.Id == child.Id && !app.Exited.IsCompleted, "Tunnel pid and lifetime");
                if (scenario == 2)
                {
                    child.Exit.SetResult();
                    await app.Exited.WaitAsync(token);
                    try { await app.DisposeAsync(); throw new Exception("Lost service not reported"); }
                    catch (EngineFailure) { }
                }
                else await app.DisposeAsync();
                Check(app.Exited.IsCompleted, "Stop acknowledgement");
            }
            await serve;
            Check(child.Stopped && !Directory.Exists(stage), "Tunnel cleanup");
            if (assets != null)
            {
                foreach (string key in TunnelServer.Assets) File.Delete(Path.Combine(assets, key));
                Directory.Delete(assets);
            }
        }
    }
}
