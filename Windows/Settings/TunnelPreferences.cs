using System.Text;

namespace Veil.Windows;

internal enum PingMode { Tcp, Icmp }

internal sealed record TunnelPreferences
{

    public int SocksPort { get; set; } = 10808;
    public int HttpPort { get; set; } = 10809;
    public bool Yggdrasil { get; set; }
    public string Peers { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public string Password { get; set; } = "";
    public int YggMtu { get; set; } = 1500;
    public bool UseChainEntry { get; set; } = true;

    internal string[] PeerUris => Peers.Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Keep credentials out of interpolated diagnostics.
    public override string ToString() => "TunnelPreferences";

    internal static (int Moderate, int Slow) Thresholds(PingMode mode) => (150, 350);

    internal static bool ValidPeer(string input)
    {
        if (input.Any(char.IsWhiteSpace) || !Uri.TryCreate(input, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("tls" or "tcp" or "quic" or "ws" or "wss")
            || uri.Host.Length == 0 || uri.Port is < 1 or > 65535) return false;
        // WebSocket URIs infer a default port, but the Yggdrasil peer must include one.
        string authority = input.Split("://", 2)[^1].Split('/', '?', '#')[0].Split('@')[^1];
        return authority.LastIndexOf(':') > authority.LastIndexOf(']') &&
            ushort.TryParse(authority.AsSpan(authority.LastIndexOf(':') + 1), out var port) && port > 0;
    }

    static bool ValidKey(string privateKey)
    {
        var key = privateKey.Trim();
        if (key.Length == 0 || key.Length is 64 or 128 && key.All(char.IsAsciiHexDigit)) return true;
        Span<byte> bytes = stackalloc byte[32];
        return Convert.TryFromBase64String(key, bytes, out int size) && size == 32;
    }

    internal string? Validate(int mtu)
    {
        if (SocksPort is < 1024 or > 65535 || HttpPort is < 1024 or > 65535)
            return "Для SOCKS и HTTP нужны порты от 1024 до 65535";
        if (SocksPort == HttpPort) return "Укажите разные порты для SOCKS и HTTP";
        if (mtu is < 1280 or > 1500) return "Укажите MTU для TUN от 1280 до 1500 байт";
        if (!Yggdrasil) return null;
        var peers = PeerUris;
        if (peers.Length == 0) return "Добавьте хотя бы один адрес узла Yggdrasil";
        int bad = Array.FindIndex(peers, p => !ValidPeer(p));
        if (bad >= 0) return Strings.F("Проверьте адрес узла Yggdrasil № {0} и укажите порт", bad + 1);
        if (YggMtu is < 1280 or > 65535) return "Укажите MTU для Yggdrasil от 1280 до 65535 байт";
        if (Encoding.UTF8.GetByteCount(Password) > 64) return "Пароль Yggdrasil не должен превышать 64 байта";
        if (!ValidKey(PrivateKey)) return "Для ключа Yggdrasil укажите 64 или 128 символов hex либо 32 байта в Base64";
        return null;
    }
}
