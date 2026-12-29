using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32.SafeHandles;

namespace Veil.Windows;

internal sealed class TunnelClient : ICoreSession
{
    readonly NamedPipeClientStream connection;
    readonly Task<bool> finished;
    public int Id { get; }
    public Task Exited => finished;

    private TunnelClient(NamedPipeClientStream pipe, int pid)
    {
        connection = pipe;
        Id = pid;
        finished = WaitForStop();
    }

    internal static Task<TunnelClient> Start(JsonObject config, CancellationToken token) =>
        Connect(TunnelManager.PipeName, TunnelManager.ServerPid, config, RoutingAssets.GeoDirectory, token);

    internal static async Task<TunnelClient> Connect(string name, Func<int> expectedPid, JsonObject config,
        string geoDirectory, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(3000, token);
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid) || pid <= 0 || pid != expectedPid())
                throw new IOException();

            bool geo = config.ContainsKey("geo_dir");
            if (geo) config["geo_dir"] = "attached";
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(config);
            try
            {
                if (data.Length > TunnelServer.Limit) throw new InvalidDataException();
                await pipe.WriteAsync(BitConverter.GetBytes(data.Length), token);
                await pipe.WriteAsync(data, token);
            }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(data); }
            if (geo)
            {
                foreach (string file in TunnelServer.Assets)
                {
                    await using var source = File.OpenRead(Path.Combine(geoDirectory, file));
                    if (source.Length is < 65536 or > TunnelServer.GeoLimit) throw new InvalidDataException();
                    await pipe.WriteAsync(BitConverter.GetBytes((int)source.Length), token);
                    await source.CopyToAsync(pipe, token);
                }
            }

            var response = new byte[4];
            await pipe.ReadExactlyAsync(response, token);
            int childPid = BitConverter.ToInt32(response);
            if (childPid <= 0) throw new IOException();
            return new TunnelClient(pipe, childPid);
        }
        catch
        {
            pipe.Dispose();
            token.ThrowIfCancellationRequested();
            throw new EngineFailure("Служба Veil Lite недоступна. Проверьте раздел «Туннель» в настройках.");
        }
    }

    private async Task<bool> WaitForStop()
    {
        var ack = new byte[1];
        try { return await connection.ReadAsync(ack) == 1 && ack[0] == 1; }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { return false; }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            if (!finished.IsCompleted) await connection.WriteAsync(new byte[] { 0 }, timeout.Token);
            if (await finished.WaitAsync(timeout.Token)) return;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException) { }
        finally { connection.Dispose(); }
        throw new EngineFailure("Туннель завершился неожиданно. Проверьте DNS и повторно включите и отключите TUN.");
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
}
