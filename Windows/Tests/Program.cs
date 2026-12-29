namespace Veil.Windows.Tests;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args is ["--ui"]) CheckWindows();
            else Run();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Run()
    {
        PackageTests.Run();
        Console.WriteLine("OK  Core pin and binary privacy markers");
        VaultRoundTrip();
        Console.WriteLine("OK  DPAPI, profile storage and selection");
        ImportTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Import and subscription reconciliation");
        MediaTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Country flags, QR code and scanner frames");
        EngineTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Veil Core on loopback with an isolated proxy adapter");
        RoutingTests.Run();
        RusRoutingTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  RUS domain, resolved IP and literal IPv4/IPv6 rules with isolated local endpoints");
        ServerFilterTests.Run();
        Console.WriteLine("OK  Routing, DNS, groups and server filters");
        SubscriptionTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Manual HTTPS subscriptions and local controls");
        TunnelTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Tunnel and ping preferences");
        TunnelServiceTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  Tunnel service protocol and lifecycle");
        CheckWindows();
    }

    static void CheckWindows()
    {
        UpdateTests.Run().GetAwaiter().GetResult();
        Console.WriteLine("OK  GitHub release notifications, no downloads");
        using var network = new WindowNetworkAudit();
        LocalizationTests.Run();
        Console.WriteLine("OK  Shared strings and Windows translations for 12 languages");
        WindowTests.Run();
        network.AssertQuiet();
        Console.WriteLine("OK  Main window and settings, no managed network requests");
    }

    static void VaultRoundTrip()
    {
        var path = Path.GetTempFileName();
        try
        {
            var vault = new Vault(path);
            var lib = Library.Preview();
            lib.Sources[0] = lib.Sources[0] with { Url = "https://example.invalid/do-not-store-plain" };
            lib.ReduceMotion = true;
            var id = lib.Selected!;
            lib.Sources[0].Servers[0] = lib.Sources[0].Servers[0] with { Hidden = true };
            lib.Reconcile();
            if (lib.Selected == id) throw new Exception("Hidden profile selected");
            vault.Save(lib);
            var decoded = vault.Load();
            if (decoded.Selected != lib.Selected || decoded.Sources[0].Url != lib.Sources[0].Url || !decoded.ReduceMotion)
                throw new Exception("Vault round trip");
            if (System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("do-not-store-plain"))
                throw new Exception("Plaintext in profile store");
            lib.Collapsed.Add("cloud");
            lib.Order = OrderBy.Ping;
            lib.LastReleaseCheck = DateTimeOffset.UtcNow;
            var firstWrite = vault.SaveAsync(lib);
            lib.Sources[0].Servers.Clear();
            lib.Collapsed.Clear();
            firstWrite.GetAwaiter().GetResult();
            var snapshot = vault.Load();
            if (snapshot.All.Count() != 6 || !snapshot.Collapsed.Contains("cloud") ||
                snapshot.Order != OrderBy.Ping || snapshot.LastReleaseCheck != lib.LastReleaseCheck)
                throw new Exception("Save must capture the state at the time of selection");
            var writes = Enumerable.Range(0, 20).Select(i =>
            {
                snapshot.Selected = i.ToString();
                return vault.SaveAsync(snapshot);
            }).ToArray();
            snapshot.Selected = "DE";
            vault.Save(snapshot);
            Task.WhenAll(writes).GetAwaiter().GetResult();
            if (vault.Load().Selected != "DE") throw new Exception("Older save replaced the final selection");
            File.WriteAllBytes(path, [0, 1, 2, 3]);
            try { vault.Load(); throw new Exception("Corrupt vault accepted"); }
            catch (System.Security.Cryptography.CryptographicException) { }
        }
        finally { File.Delete(path); }
    }
}
