using System.Security.Cryptography;
using System.Text;

namespace Veil.Windows.Tests;

internal static class PackageTests
{
    internal static void Run()
    {
        var terms = Path.Combine(AppContext.BaseDirectory, "Licenses", "LICENSE-DESIGN.md");
        if (!File.ReadAllText(terms).Contains("designed by duxl3ss", StringComparison.Ordinal))
            throw new InvalidDataException("Missing Veil Lite design attribution in distribution");

        // Regression guard for the shipped binaries, not proof of network behavior.
        // Never log a builder's local directory name or a binary string dump.
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] oldMarkers =
        [
            "X-Veil-Ping", "veil-updates.faustyu.xyz", "UpdatePingTracker", "X-HWID",
            "gstatic.com/generate_204", "The-Veil-Foundation/veil-macos", "speed.cloudflare.com"
        ];
        foreach (var name in new[] { "VeilLite.dll", "Veil.Tunnel.dll", "veil-core.exe" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name));
            bool Includes(string value) =>
                bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(value)) >= 0 ||
                bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(value)) >= 0;

            if (oldMarkers.Any(Includes))
                throw new InvalidDataException($"Legacy reporting or test endpoint in {name}");
            if (home.Length > 3 && (Includes(home + "\\") || Includes(home.Replace('\\', '/') + "/")))
                throw new InvalidDataException($"Local user path in {name}. Build the core with Windows/Tools/Build.ps1.");
            if (name == "veil-core.exe" && Convert.ToHexString(SHA256.HashData(bytes)) != CoreChild.CoreHash)
                throw new InvalidDataException("Core and service were built separately");
        }
    }
}
