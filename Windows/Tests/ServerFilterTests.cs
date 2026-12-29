namespace Veil.Windows.Tests;

internal static class ServerFilterTests
{
    internal static void Run()
    {
        var node = new Server("alpha", "Premium [Work] IPTV", "US", "vless", "vless://test.invalid?type=grpc&security=reality")
        {
            Tags = ["Work", "Home"]
        };
        if (!ServerFacets.Tags(node, true).SequenceEqual(["Work", "Home", "grpc", "reality", "premium"])
            || !ServerFacets.Tags(node, false).SequenceEqual(["Work", "Home"]))
            throw new Exception("Manual tags must take precedence over derived labels");
        var edited = node with { Alias = "IPv6 · lite" };
        if (!ServerFacets.Tags(edited, true).Contains("ipv6") || ServerFacets.Tags(edited, true).Contains("premium"))
            throw new Exception("Derived labels must follow a renamed node");
        var lib = Library.Preview();
        if (ServerFacets.Country(lib, node) != "US") throw new Exception("Country fallback");
    }
}
