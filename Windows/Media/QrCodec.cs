using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;
using static Veil.Windows.Strings;

namespace Veil.Windows;

public static class QrCodec
{
    public static BitmapSource Render(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException(L("Нет данных для QR-кода"));
        try
        {
            // Let ZXing fit a whole number of pixels per module and preserve the quiet zone.
            var bits = new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 600, 600,
                new Dictionary<EncodeHintType, object> { [EncodeHintType.CHARACTER_SET] = "UTF-8" });
            var pixels = new byte[bits.Height * bits.Width];
            for (int y = 0; y < bits.Height; y++)
                for (int x = 0; x < bits.Width; x++)
                    pixels[y * bits.Width + x] = bits[x, y] ? (byte)0 : (byte)255;
            var image = BitmapSource.Create(bits.Width, bits.Height, 96, 96, PixelFormats.Gray8, null, pixels, bits.Width);
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is WriterException or ArgumentException)
        {
            throw new InvalidOperationException(L("Данные не помещаются в QR-код. Скопируйте ссылку."));
        }
    }

    public static string ReadFile(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 32 * 1024 * 1024)
                throw new InvalidDataException(L("Выберите изображение размером до 32 МБ"));
            string? result = Decode(file, cameraFrame: false, out _);
            return !string.IsNullOrWhiteSpace(result) ? result : throw new InvalidDataException(L("QR-код не найден"));
        }
        catch (InvalidDataException) { throw; }
        catch (Exception)
        {
            // WIC and I/O errors can include the image path. Keep it out of diagnostics.
            throw new InvalidDataException(L("Не удалось прочитать изображение с QR-кодом"));
        }
    }

    public static Task<string?> ScanAsync(Window owner) => CameraScanner.ScanAsync(owner);

    internal static string? Decode(Stream stream, bool cameraFrame, out BitmapSource? preview)
    {
        var source = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand).Frames[0];
        if ((long)source.PixelWidth * source.PixelHeight > 24_000_000)
            throw new InvalidDataException(L("Выберите изображение до 24 мегапикселей"));
        var gray = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
        var pixels = new byte[gray.PixelWidth * gray.PixelHeight];
        gray.CopyPixels(pixels, gray.PixelWidth, 0);
        preview = null;
        if (cameraFrame)
        {
            preview = BitmapSource.Create(gray.PixelWidth, gray.PixelHeight, 96, 96, PixelFormats.Gray8, null, pixels, gray.PixelWidth);
            preview.Freeze();
        }
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = !cameraFrame,
            Options = new DecodingOptions
            {
                PossibleFormats = new[] { BarcodeFormat.QR_CODE },
                TryHarder = !cameraFrame,
                TryInverted = true
            }
        };
        return reader.Decode(pixels, gray.PixelWidth, gray.PixelHeight, RGBLuminanceSource.BitmapFormat.Gray8)?.Text;
    }
}
