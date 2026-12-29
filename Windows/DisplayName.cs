using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace Veil.Windows;

// Visual labels only. The original provider string is still needed for refresh,
// searching and export. A weak cache avoids re-parsing hundreds of labels per ping.
internal sealed record DisplayName(string Text, string Flag)
{
    static readonly ConditionalWeakTable<string, DisplayName> Labels = new();
    internal static DisplayName From(string name) => Labels.GetValue(name, Parse);

    static DisplayName Parse(string name)
    {
        // Keep intentional spacing and punctuation when the label is already plain.
        foreach (var rune in name.EnumerateRunes())
            if (Pictograph(rune.Value) || rune.Value == 0x20e3) return WithoutDecorations(name);
        return new(name.Trim(), "");
    }

    static DisplayName WithoutDecorations(string name)
    {
        string flag = "";
        var text = new StringBuilder(name.Length);
        bool space = false;
        // Consume whole graphemes, including skin tones, keycaps and ZWJ families.
        for (int i = 0; i < name.Length;)
        {
            int length = StringInfo.GetNextTextElementLength(name.AsSpan(i));
            var cluster = name.AsSpan(i, length);
            i += length;
            Rune.DecodeFromUtf16(cluster, out var first, out _);
            int code = first.Value;
            if (flag.Length == 0 && code is >= 0x1F1E6 and <= 0x1F1FF && length >= 4 &&
                Rune.DecodeFromUtf16(cluster[2..], out var second, out _) == System.Buffers.OperationStatus.Done &&
                second.Value is >= 0x1F1E6 and <= 0x1F1FF)
                flag = new string([(char)('A' + code - 0x1F1E6), (char)('A' + second.Value - 0x1F1E6)]);

            if (Rune.IsWhiteSpace(first) || Pictograph(code) || cluster.Contains('\u20e3'))
            {
                space = text.Length > 0;
                continue;
            }
            if (space && code is not (',' or '.' or ':' or ';' or ')' or ']' or '}'))
                text.Append(' ');
            text.Append(cluster);
            space = false;
        }
        return new(text.ToString(), flag);
    }

    // Include the decorative outline star often paired with lightning in server lists.
    // Plain digits, # and * are text unless they belong to an emoji keycap.
    static bool Pictograph(int code) => code is
        >= 0x1f000 and <= 0x1faff or >= 0x2600 and <= 0x27bf or
        0xa9 or 0xae or 0x203c or 0x2049 or 0x2122 or 0x2139 or
        >= 0x2194 and <= 0x2199 or 0x21a9 or 0x21aa or 0x231a or 0x231b or
        0x2328 or 0x23cf or >= 0x23e9 and <= 0x23f3 or >= 0x23f8 and <= 0x23fa or
        0x24c2 or 0x25aa or 0x25ab or 0x25b6 or 0x25c0 or >= 0x25fb and <= 0x25fe or
        0x2934 or 0x2935 or >= 0x2b05 and <= 0x2b07 or 0x2b1b or 0x2b1c or 0x2b50 or
        0x2b55 or 0x3030 or 0x303d or 0x3297 or 0x3299 or 0xfe0f or 0xfe0e or
        0x200b or 0x200d or 0xfffd or >= 0xe0020 and <= 0xe007f;
}
