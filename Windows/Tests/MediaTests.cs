using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Veil.Windows.Tests;

public static class MediaTests
{
    public static Task Run()
    {
        foreach (var code in new[] { "nl", "DE", "FI", "SE", "US", "JP", "UK", "BR", "RU", "ZA" })
        {
            if (CountryFlag.Create(code) is not System.Windows.Shapes.Rectangle
                { Width: 24, Height: 16, RadiusX: 2, Fill: ImageBrush { ImageSource: BitmapSource tile } })
                throw new Exception($"Missing flag {code}");
            var sample = new byte[4];
            tile.CopyPixels(new Int32Rect(20, 6, 1, 1), sample, 4, 0);
            if (sample[3] < 230 || (code == "nl" && sample[2] <= sample[0]))
                throw new Exception($"Invalid flag {code}");
        }
        if (CountryFlag.Create("ZZ", 30) is not System.Windows.Shapes.Path { Width: 30, Height: 20 })
            throw new Exception("Missing fallback icon");

        const string payload = "Тест QR · 東京 · 01";
        var image = QrCodec.Render(payload);
        if (!image.IsFrozen) throw new Exception("Generated QR is not frozen");
        var path = Path.GetTempFileName();
        try
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) png.Save(file);
            if (QrCodec.ReadFile(path) != payload) throw new Exception("QR round trip failed");
            using (var file = File.OpenRead(path))
            {
                if (QrCodec.Decode(file, cameraFrame: true, out var preview) != payload || preview is not { IsFrozen: true })
                    throw new Exception("QR preview failed on a synthetic frame");
            }
            File.WriteAllText(path, payload);
            try { QrCodec.ReadFile(path); throw new Exception("Corrupt image accepted"); }
            catch (InvalidDataException ex) when (!ex.Message.Contains(path) && !ex.Message.Contains(payload)) { }
        }
        finally { File.Delete(path); }
        return Task.CompletedTask;
    }
}
