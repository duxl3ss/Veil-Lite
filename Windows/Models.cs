using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Veil.Windows;

public sealed record Server(string Id, string Name, string Country, string Protocol, string Profile)
{
    public bool Pinned { get; init; }
    public string[] Tags { get; init; } = [];
    public bool Hidden { get; init; }
    public string? Alias { get; init; }
    [JsonIgnore] public string Title => string.IsNullOrWhiteSpace(Alias) ? Name : Alias;
}

public sealed record Source(string Id, string Name, List<Server> Servers)
{
    public bool Pinned { get; init; }
    public string? Url { get; init; }
    public DateTimeOffset? Expiry { get; init; }
}

internal enum GroupBy { Source, Country, Protocol, Tag, None }
internal enum OrderBy { Manual, Name, Ping }

internal sealed class Library
{
    public List<Source> Sources { get; init; } = [];
    public string? Selected { get; set; }
    public string? Entry { get; set; }
    public bool Tun { get; set; }
    public int Mtu { get; set; } = 1500;
    public bool Ipv4Only { get; set; }
    public bool Tray { get; set; }
    public DateTimeOffset? LastReleaseCheck { get; set; }
    public bool ConnectOnStart { get; set; }
    public bool ReduceMotion { get; set; }
    public TunnelPreferences Tunnel { get; set; } = new();
    public RoutingSettings Routing { get; set; } = new();
    public PingMode PingMode { get; set; } = PingMode.Tcp;
    public GeneralSettings General { get; set; } = new();
    public HashSet<string> Collapsed { get; init; } = [];
    public GroupBy Group { get; set; }
    public OrderBy Order { get; set; }

    [JsonIgnore] public IEnumerable<Server> All => Sources.SelectMany(s => s.Servers);
    public Server? Find(string? id) => id == null ? null : All.FirstOrDefault(s => s.Id == id);
    public Source Owner(Server server) => Sources.First(s => s.Servers.Contains(server));

    public void Reconcile()
    {
        if (Find(Entry) is not { Hidden: false }) Entry = null;
        if (Find(Selected) is not { Hidden: false } || Selected == Entry)
            Selected = All.FirstOrDefault(s => !s.Hidden && s.Id != Entry)?.Id;
        if (Selected == null && Entry != null)
        {
            Selected = Entry;
            Entry = null;
        }
    }

    public void Add(Source source)
    {
        if (source.Servers.Count == 0) throw new InvalidDataException("Серверы не найдены");
        if (source.Url != null && Sources.Any(s => s.Url == source.Url))
            throw new InvalidDataException("Такая подписка уже есть. Используйте обновление");
        var ids = All.Select(s => s.Id).ToHashSet();
        var rows = source.Servers.Select(s => ids.Add(s.Id) ? s : s with { Id = Guid.NewGuid().ToString() }).ToList();
        if (source.Url == null && Sources.FirstOrDefault(s => s.Url == null) is { } manual)
            manual.Servers.AddRange(rows);
        else Sources.Add(source with { Id = Guid.NewGuid().ToString(), Name = source.Url == null ? "Мои серверы" : source.Name, Servers = rows });
        Reconcile();
    }

    public static Library Preview()
    {
        var rows = new List<Server>();
        void Add(string name, string country, string protocol) =>
            rows.Add(new(country, name, country, protocol, ""));
        Add("Амстердам", "NL", "VLESS");
        Add("Франкфурт", "DE", "VLESS");
        Add("Хельсинки", "FI", "Hysteria2");
        Add("Стокгольм", "SE", "Trojan");
        Add("Нью-Йорк", "US", "SS");
        Add("Токио", "JP", "AnyTLS");
        return new()
        {
            Selected = "NL",
            Sources = [new("cloud", "Demo", rows) { Expiry = new DateTimeOffset(2027,1,22,0,0,0,TimeSpan.Zero) }]
        };
    }
}

// One encrypted, atomically replaced file. Never fall back to plaintext on DPAPI errors.
internal sealed class Vault(string path)
{
    public static Vault Default => new(Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "VeilLite", "profiles.dat"));

    public Library Load()
    {
        if (!File.Exists(path)) return new();
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<Library>(plain) ?? throw new InvalidDataException(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Save(Library library)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var plain = JsonSerializer.SerializeToUtf8Bytes(library);
        try
        {
            var bytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, true);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
}
