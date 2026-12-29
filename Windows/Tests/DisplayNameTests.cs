using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Veil.Windows.Tests;

internal static class DisplayNameTests
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Run()
    {
        const string title = "🎮 ⚡ ☆ LTE Авто - 🇩🇪 Германия #2";
        string link = "trojan://sample@one.invalid:443#" + Uri.EscapeDataString(title);
        var server = ProfileParser.Parse(link, false, default).Single();
        Check(server.DisplayTitle == "LTE Авто - Германия #2" && server.DisplayCountry == "DE",
            "Decorations are removed, the embedded flag remains a distinct country");
        Check(server.Title == title && server.Name == title && ProfileImport.Export(server) == link,
            "Source name, automatic routing filters and exported profile keep the original label");
        Check((server with { Country = "NL" }).DisplayCountry == "NL", "Explicit country wins");
        Check((server with { Alias = "Мой 🏠 сервер" }).DisplayTitle == "Мой 🏠 сервер", "Keep user aliases");
        Check((server with { Name = "⚡⚡" }).DisplayTitle == server.Protocol, "Short fallback for emoji-only names");
        Check(DisplayName.From("⚡ ☆ Авто | Самый быстрый").Text == "Авто | Самый быстрый", "Status title");
        Check(SubscriptionMonogram.Initial("🚀 4K Тест\ud83c") == 'K' && SubscriptionMonogram.Initial("\ud83d") == 'V',
            "Truncated provider names cannot break initial extraction");
        Check(DisplayName.From("⚡️🧑🏽‍💻 Paris 🏳️‍🌈 1️⃣ ♥️ #12 5G 🇫🇷").Text == "Paris #12 5G",
            "Emoji sequences leave no joiners, selectors or modifiers");
        Check(DisplayName.From("東京 🔥 São Paulo · 10 Гбит/с (IPv6) #2").Text == "東京 São Paulo · 10 Гбит/с (IPv6) #2",
            "Multilingual names retain accents, punctuation and digits");

        var source = new Source("s", "🔥 Quattro VPN", [server]);
        var restored = JsonSerializer.Deserialize<Source>(JsonSerializer.Serialize(source))!;
        Check(restored.Title == "Quattro VPN" && restored.Name == source.Name &&
              restored.Servers.Single().DisplayTitle == server.DisplayTitle, "Persist original names only");
        foreach (var (name, letter) in new (string, char)[]
        {
            ("🔥 Quattro VPN", 'Q'), ("45 ✨ Пулкин", 'P'), ("📡 Жар", 'Z'), ("Щит", 'S'),
            ("Йота", 'Y'), ("Чай", 'C'), ("Ёж", 'Y'), ("Яндекс", 'Y'), ("🇨🇦 Élite", 'E'),
            ("東京 · alpha", 'A'), ("🚀 42", 'V')
        })
            Check(SubscriptionMonogram.Initial(name) == letter, $"Initial for {name}");

        var drawings = new HashSet<ImageSource>();
        foreach (char ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        {
            var large = (Image)SubscriptionMonogram.Create(ch.ToString());
            var small = (Image)SubscriptionMonogram.Create(ch.ToString().ToLowerInvariant(), 16);
            Check(large.Source.IsFrozen && drawings.Add(large.Source) && ReferenceEquals(large.Source, small.Source) &&
                  small.Width == 16 && small.Height == 16 && small.FlowDirection == FlowDirection.LeftToRight &&
                  !small.IsHitTestVisible, $"Single reusable vector tile for {ch}");
        }
    }
}
