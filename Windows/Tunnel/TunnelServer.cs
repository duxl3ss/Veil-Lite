using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Veil.Windows;

internal static class TunnelServer
{
    internal static NamedPipeServerStream Create(string name, SecurityIdentifier user)
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(user, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, acl);
    }

    internal static async Task Listen(SecurityIdentifier owner, Action ready, CancellationToken stop)
    {
        using var pipe = Create(TunnelManager.PipeName, owner);
        ready();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await pipe.WaitForConnectionAsync(stop);
                await Serve(pipe, async (bytes, token) =>
                    await CoreChild.Start(bytes, true, token), stop);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or InvalidOperationException
                or ArgumentException or JsonException or FormatException or OverflowException
                or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                // Invalid input, a lost session, or startup failure. Never log the payload.
            }
            finally
            {
                try { pipe.Disconnect(); }
                catch (Exception e) when (e is IOException or InvalidOperationException) { }
            }
        }
    }

    internal const int Limit = 16 << 20;
    internal const int GeoLimit = 96 << 20;
    internal static readonly string[] Assets = ["geoip.dat", "geosite.dat"];

    internal static async Task Serve(Stream pipe, Func<byte[], CancellationToken, Task<ICoreSession>> start,
        CancellationToken stop)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        var payload = new byte[await Size(pipe, Limit, token)];
        JsonObject config;
        try
        {
            await pipe.ReadExactlyAsync(payload, token);
            config = Validate(payload);
        }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(payload); }
        string? assets = null;
        try
        {
            if (config.ContainsKey("geo_dir"))
            {
                // A fresh system temp directory. The caller never specifies a privileged file path.
                assets = Directory.CreateTempSubdirectory("Veil-").FullName;
                foreach (string name in Assets)
                    await ReadAsset(pipe, Path.Combine(assets, name), token);
                config["geo_dir"] = assets;
            }
            await using (var child = await start(JsonSerializer.SerializeToUtf8Bytes(config), token))
            {
                await pipe.WriteAsync(BitConverter.GetBytes(child.Id), token);
                // One session per pipe. A crash or logoff closes the handle just like an explicit stop.
                using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var disconnect = pipe.ReadAsync(new byte[1], lifetime.Token).AsTask();
                var exited = child.Exited;
                if (await Task.WhenAny(disconnect, exited) == exited)
                {
                    lifetime.Cancel();
                    try { await disconnect; } catch (OperationCanceledException) { }
                    return;
                }
                if (await disconnect == 0) return;
            }
            // Only acknowledge after the adapter and DNS rules have been released.
            await pipe.WriteAsync(new byte[] { 1 }, stop);
            using var drain = CancellationTokenSource.CreateLinkedTokenSource(stop);
            drain.CancelAfter(TimeSpan.FromSeconds(2));
            if (await pipe.ReadAsync(new byte[1], drain.Token) != 0) throw new InvalidDataException();
        }
        finally
        {
            if (assets != null)
            {
                foreach (string name in Assets) File.Delete(Path.Combine(assets, name));
                Directory.Delete(assets);
            }
        }
    }

    private static async Task<int> Size(Stream pipe, int max, CancellationToken token)
    {
        var bytes = new byte[4];
        await pipe.ReadExactlyAsync(bytes, token);
        int size = BitConverter.ToInt32(bytes);
        return size > 0 && size <= max ? size : throw new InvalidDataException();
    }

    private static async Task ReadAsset(Stream pipe, string path, CancellationToken token)
    {
        int left = await Size(pipe, GeoLimit, token);
        if (left < 65536) throw new InvalidDataException();
        var buffer = new byte[65536];
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        while (left > 0)
        {
            var part = buffer.AsMemory(0, Math.Min(left, buffer.Length));
            await pipe.ReadExactlyAsync(part, token);
            if (output.Position == 0 && buffer[0] != 10) throw new InvalidDataException();
            await output.WriteAsync(part, token);
            left -= part.Length;
        }
    }

    internal static JsonObject Validate(byte[] bytes)
    {
        var root = JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
            as JsonObject ?? throw new InvalidDataException();
        Require(root, "active", "profiles", "control", "tun", "socks_port", "http_port", "log_level",
            "options", "shared_outbounds", "shared_balancers", "geo_dir");
        var tun = Require(root["tun"], "enabled", "ipv4_only", "mtu");
        var api = Require(root["control"], "listen", "secret");
        Require(root["options"], "routingMode", "routingRules", "fakeDns", "ipv4Only", "dns", "debugLog");
        int http = (int?)root["http_port"] ?? -1, socks = (int?)root["socks_port"] ?? -1;
        if ((bool?)tun["enabled"] != true || (int?)tun["mtu"] is not (>= 1280 and <= 1500) ||
            (bool?)tun["ipv4_only"] == null || (string?)api["secret"] is not { Length: 64 } key ||
            !key.All(char.IsAsciiHexDigit) || (string?)api["listen"] is not string addr ||
            !addr.StartsWith("127.0.0.1:", StringComparison.Ordinal) ||
            !ushort.TryParse(addr.AsSpan(10), out ushort port) || port < 1024 || addr != $"127.0.0.1:{port}" ||
            port == http || port == socks || http is not (0 or >= 1024 and <= 65535) ||
            socks is not (0 or >= 1024 and <= 65535) || (http != 0 && http == socks) ||
            (string?)root["log_level"] != "none" || (bool?)root["options"]?["debugLog"] == true ||
            (string?)root["active"] is not { Length: > 0 } id || root["profiles"] is not JsonObject profiles ||
            profiles[id] is not (JsonObject or JsonArray) ||
            profiles.Any(item => item.Value is not (JsonObject or JsonArray)) ||
            root.ContainsKey("geo_dir") && (string?)root["geo_dir"] != "attached" ||
            root.ContainsKey("shared_outbounds") && root["shared_outbounds"] is not JsonArray ||
            root.ContainsKey("shared_balancers") && root["shared_balancers"] is not JsonArray)
            throw new InvalidDataException();
        return root;

        static JsonObject Require(JsonNode? node, params string[] keys) =>
            node is JsonObject obj && obj.All(k => keys.Contains(k.Key)) ? obj : throw new InvalidDataException();
    }
}
