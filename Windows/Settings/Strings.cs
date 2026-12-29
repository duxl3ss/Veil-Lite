using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Veil.Windows;

// Shared labels come from Veil's Localizable.strings. Windows/Localization/*.tsv rows
// either point to an existing English key or supply the desktop-specific copy.
internal static class Strings
{
    static readonly CultureInfo SystemLanguage = CultureInfo.CurrentUICulture;
    internal static readonly string[] Languages = ["ru", "en", "zh", "es", "hi", "ar", "fr", "pt", "de", "ja", "id", "tr"];
    sealed record Locale(string Code, CultureInfo Culture, Dictionary<string, string> Table);
    static readonly ConcurrentDictionary<string, Dictionary<string, string>> Tables = new();
    static volatile Locale active = new("ru", CultureInfo.GetCultureInfo("ru-RU"), new());
    internal static string Current => active.Code;
    internal static CultureInfo UiCulture => active.Culture;
    static readonly Lazy<string[][]> Rows = new(ReadRows);

    static string[][] ReadRows()
    {
        var assembly = typeof(Strings).Assembly;
        var rows = new List<string[]>();
        foreach (var name in assembly.GetManifestResourceNames().Order(StringComparer.Ordinal))
        {
            if (!name.StartsWith("Veil.Windows.Locale.", StringComparison.Ordinal) || !name.EndsWith(".tsv", StringComparison.Ordinal)) continue;
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!, Encoding.UTF8, true);
            if (reader.ReadLine() != string.Join('\t', Languages)) throw new InvalidDataException(name);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var fields = line.Replace("\\n", "\n").Split('\t');
                if ((fields.Length != 2 && fields.Length != Languages.Length) || fields.Any(string.IsNullOrWhiteSpace))
                    throw new InvalidDataException($"{name}: {fields[0]}");
                rows.Add(fields);
            }
        }
        return [.. rows];
    }

    static Dictionary<string, string> Read(string locale)
    {
        var assembly = typeof(Strings).Assembly;
        var name = assembly.GetManifestResourceNames().FirstOrDefault(n =>
            n.Replace('\\', '/').EndsWith($"Veil.Locale.{locale}.lproj/Localizable.strings", StringComparison.Ordinal));
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        if (name == null || assembly.GetManifestResourceStream(name) is not { } stream) return entries;
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        while (reader.ReadLine() is { } line)
        {
            int split = line.IndexOf("\" = \"", StringComparison.Ordinal);
            if (split <= 1 || line[0] != '"' || !line.EndsWith("\";", StringComparison.Ordinal)) continue;
            entries[Regex.Unescape(line[1..split])] = Regex.Unescape(line[(split + 5)..^2]);
        }
        return entries;
    }

    static Dictionary<string, string> Load(string code)
    {
        var table = Read(code);
        int index = Array.IndexOf(Languages, code);
        foreach (var row in Rows.Value)
        {
            // The English column is also the fallback for a missing shared key.
            table[row[0]] = row.Length == Languages.Length ? row[index] : table.GetValueOrDefault(row[1], row[1]);
        }
        return table;
    }

    internal static string Set(string code)
    {
        string culture = code == "system" ? SystemLanguage.TwoLetterISOLanguageName : code;
        if (!Languages.Contains(culture)) culture = "en";
        var language = code == "system" && SystemLanguage.TwoLetterISOLanguageName == culture
            ? SystemLanguage : CultureInfo.CreateSpecificCulture(culture);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = language;
        if (culture == Current && language.Equals(UiCulture)) return culture;
        // Russian text is already embedded in the controls. Avoid parsing every translation at startup.
        active = new(culture, language, culture == "ru" ? new() : Tables.GetOrAdd(culture, Load));
        return culture;
    }

    internal static string L(string text)
    {
        var locale = active;
        if (locale.Code == "ru" || string.IsNullOrEmpty(text)) return text;
        return locale.Table.GetValueOrDefault(text, text);
    }

    // macOS uses NSString format directives, including reordered arguments.
    // Keep literal percent signs and values from profiles out of the parser.
    static readonly Regex Directive = new(@"%%|%(?:(\d+)\$)?(?:ll|l|z)?[@diu]", RegexOptions.CultureInvariant);
    internal static string F(string text, params object?[] values)
    {
        int next = 0;
        var format = Directive.Replace(L(text), match =>
        {
            if (match.Value == "%%") return "%";
            int index = match.Groups[1].Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1 : next++;
            return "{" + index + "}";
        });
        return string.Format(UiCulture, format, values);
    }
}
