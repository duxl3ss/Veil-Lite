// Veil Lite UI: designed by duxl3ss. GPLv3 §7(b,c): see ../LICENSE-DESIGN.md.
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Veil.Windows;

internal static class SubscriptionMonogram
{
    internal static char Initial(string name)
    {
        // Use the first letter of each transliteration (Ж → Zh, Щ → Shch).
        // A provider label can end halfway through a surrogate pair after truncation.
        // Normalize only complete letters, skipping invalid input and pictographs.
        foreach (var rune in DisplayName.From(name).Text.EnumerateRunes())
        {
            if (!Rune.IsLetter(rune)) continue;
            char upper = char.ToUpperInvariant(rune.ToString().Normalize(NormalizationForm.FormKC)[0]);
            if (char.IsAsciiLetter(upper)) return upper;
            char latin = upper switch
            {
                'А' or 'Ә' or 'Æ' => 'A', 'Б' => 'B', 'В' => 'V', 'Г' or 'Ґ' => 'G', 'Д' or 'Ђ' or 'Ð' => 'D',
                'Е' or 'Э' => 'E', 'Ж' or 'З' or 'Ѕ' => 'Z', 'И' or 'І' or 'Ї' => 'I', 'Ј' => 'J',
                'К' or 'Қ' or 'Х' => 'K', 'Л' or 'Љ' or 'Ł' => 'L', 'М' => 'M', 'Н' or 'Њ' or 'Ң' => 'N',
                'О' or 'Ө' or 'Ø' or 'Œ' => 'O', 'П' => 'P', 'Р' => 'R', 'С' or 'Ш' or 'Щ' or 'ẞ' or 'ß' => 'S',
                'Т' or 'Ц' => 'T', 'У' or 'Ў' or 'Ү' or 'Ұ' => 'U', 'Ф' => 'F', 'Һ' => 'H',
                'Ч' or 'Ћ' => 'C', 'Ё' or 'Й' or 'Ы' or 'Ю' or 'Я' or 'Є' => 'Y',
                _ => upper.ToString().Normalize(NormalizationForm.FormD)[0]
            };
            if (char.IsAsciiLetter(latin)) return latin;
        }
        return 'V';
    }

    internal static FrameworkElement Create(string name, double size = 22) => new Image
    {
        Source = Letters[Initial(name) - 'A'],
        Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
        FlowDirection = FlowDirection.LeftToRight, IsHitTestVisible = false, SnapsToDevicePixels = true
    };

    // Two ribbons on a 24-unit tile, matching the folded V on the application icon.
    // Each frozen drawing is reused by every header and source tab at any DPI.
    static readonly DrawingImage[] Letters = BuildLetters();

    static DrawingImage[] BuildLetters()
    {
        Brush graphite = Ui.Paint("#131820"), white = Ui.Paint("#FAFCFF"), blue = Ui.Paint("#83CEFF");
        var rim = new Pen(Ui.Paint("#34404E"), 1);
        DrawingImage Letter(string body, string fold)
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRoundedRectangle(graphite, rim, new Rect(.5, .5, 23, 23), 5, 5);
                dc.DrawGeometry(white, null, Geometry.Parse(body));
                dc.DrawGeometry(blue, null, Geometry.Parse(fold));
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        return [
            /* A */ Letter("M3 20L10 4H14L10 13.5H13L14.5 17H8.5L7 20Z", "M14.5 6L21 20H16.5L12.5 10.5Z"),
            /* B */ Letter("M5 4H9V10.5H14Q19.5 10.5 19.5 15Q19.5 20 14 20H5Z M9 13.5V17H13.5Q15.5 17 15.5 15.25Q15.5 13.5 13.5 13.5Z",
                           "M10.5 4H14Q19 4 19 8Q19 10 18 10.5L14.5 9.5Q16 7 13 7H10.5Z"),
            /* C */ Letter("M12 4L10 8Q8 9 8 12Q8 16.5 12.5 16.5Q15 16.5 16.5 14.5L20 16.5Q17.5 20.5 12 20.5Q4 20.5 4 12Q4 5 12 4Z",
                           "M14 4Q18 4.5 20 8L16.5 10Q15 7.5 12.5 7.5Z"),
            /* D */ Letter("M5 4H9V16.5H12Q16 16.5 16 12H20Q20 20 12 20H5Z",
                           "M10.5 4H12Q19.5 4 20 10.5H16Q15 7.5 12 7.5H10.5Z"),
            /* E */ Letter("M5 4H9V10H17V13.5H9V16.5H19L17.5 20H5Z", "M10.5 4H19L17.5 7.5H10.5Z"),
            /* F */ Letter("M5 4H9V10.5H17L15.5 14H9V20H5Z", "M10.5 4H20L18.5 7.5H10.5Z"),
            /* G */ Letter("M12 4L10 8Q8 9 8 12Q8 16.5 12.5 16.5Q16 16.5 16.5 14H12V11H20.5Q21 20.5 12 20.5Q4 20.5 4 12Q4 5 12 4Z",
                           "M14 4Q18 4.5 20 8L16.5 10Q15 7.5 12.5 7.5Z"),
            /* H */ Letter("M5 4H9V10H19V20H15V14H9V20H5Z", "M15 4H19V8.5H15Z"),
            /* I */ Letter("M10 8H14V16.5H18V20H6V16.5H10Z", "M6 4H18L16.5 7H6Z"),
            /* J */ Letter("M14 4H18V14Q18 20 11 20Q5 20 5 14H9Q9 16.5 11.5 16.5Q14 16.5 14 14Z", "M7 4H12.5V7.5H5.5Z"),
            /* K */ Letter("M5 4H9V10H12L20 20H15L9 12.5V20H5Z", "M15 4H20L14 10.5L11.5 8.5Z"),
            /* L */ Letter("M6 4H10V20H6Z", "M11.5 16H19L17.5 20H11.5Z"),
            /* M */ Letter("M3 20V4H7L12 12L17 4H21L12 19L7 11V20Z", "M17 13L21 6.5V20H17Z"),
            /* N */ Letter("M5 20V4H9L19 17V20H15.5L9 11V20Z", "M15 4H19V14.5L15 9.5Z"),
            /* O */ Letter("M12 4L10 8Q8 9 8 12Q8 16.5 12 16.5Q16 16.5 16 12H20Q20 20.5 12 20.5Q4 20.5 4 12Q4 5 12 4Z",
                           "M14 4Q19.5 4.5 20 10.5H16Q15.5 7.5 12.5 7.5Z"),
            /* P */ Letter("M5 4H9V20H5Z", "M10.5 4H13Q19.5 4 19.5 9.5Q19.5 15 13 15H10.5V11.5H13Q15.5 11.5 15.5 9.5Q15.5 7.5 13 7.5H10.5Z"),
            /* Q */ Letter("M4 12Q4 4 12 4Q20 4 20 12Q20 14.5 18.5 16L15.5 13Q17 7.5 12 7.5Q8 7.5 8 12Q8 16.5 12 16.5H13L16 19.5Q14.5 20.5 12 20.5Q4 20.5 4 12Z",
                           "M11 13H16L22 20.5H17Z"),
            /* R */ Letter("M5 4H9V20H5Z M9 11H14L20 20H15Z",
                           "M10.5 4H14Q19.5 4 19.5 9Q19.5 12 17 13L15 10Q17 7.5 13.5 7.5H10.5Z"),
            /* S */ Letter("M12 4L10.5 7.5Q7 9 13 10Q19.5 11 19 15.5Q18.5 20 12 20Q7 20 4.5 17L7.5 14.5Q10 17 13 16.5Q17 15.5 11 13.5Q4.5 12.5 5 8Q5.5 4 12 4Z",
                           "M14 4Q17.5 4.5 19 7L16 9Q14.5 7.5 12.5 7.5Z"),
            /* T */ Letter("M4 4H14V20H10V8H4Z", "M15.5 4H20L18.5 8H15.5Z"),
            /* U */ Letter("M5 4H9V13Q9 16.5 12 16.5Q15 16.5 15 13V11H19V13Q19 20 12 20Q5 20 5 13Z", "M15 4H19V9.5H15Z"),
            /* V */ Letter("M3 3H9L14 16L11 22Z", "M15 3H21L16 14L13 7Z"),
            /* W */ Letter("M2 4H6L8.5 13L11 6H14L18 17L17 20H14L12 13L10 20H7Z", "M18 4H22L18.5 14.5L16.5 9Z"),
            /* X */ Letter("M4 4H9L20 20H15L12 15.5L9 20H4L9.5 12Z", "M15 4H20L14.5 11L12.5 8Z"),
            /* Y */ Letter("M3 4H8L14 14V20H10V15Z", "M16 4H21L15 12.5L12.5 8.5Z"),
            /* Z */ Letter("M16 4H20V7L10 16.5H20L18.5 20H4V17Z", "M5 4H14L11 7.5H4Z")
        ];
    }
}
