using System.Text;
using ZXing;
using ZXing.Common;

namespace CtxDrop.Core;

/// <summary>A generated barcode image in BGRA byte order, independent of any image or UI framework.</summary>
public sealed record BarcodePixels(int Width, int Height, byte[] Bgra);

/// <summary>A decoded payload, returned as text only. URLs and other contents are never opened or executed.</summary>
public sealed record BarcodePayload(string Format, string Text);

/// <summary>Bounded host-neutral QR and barcode operations using the pinned managed ZXing.Net library.</summary>
public static class BarcodeUtilities
{
    /// <summary>Encodes QR, Code 128 or EAN-13 into at most 2048 by 2048 BGRA pixels.</summary>
    public static BarcodePixels Encode(string text, string format, int size = 512)
    {
        if (string.IsNullOrWhiteSpace(text) || Encoding.UTF8.GetByteCount(text) > 2048)
            throw new ArgumentException("Use 1 to 2048 UTF-8 bytes of barcode text.");
        if (size is < 128 or > 2048) throw new ArgumentOutOfRangeException(nameof(size));
        var kind = format switch { "qr" => BarcodeFormat.QR_CODE, "code128" => BarcodeFormat.CODE_128, "ean13" => BarcodeFormat.EAN_13,
            _ => throw new ArgumentException("Choose QR, Code 128 or EAN-13.") };
        if (kind == BarcodeFormat.CODE_128 && (text.Length > 120 || text.Any(c => c is < ' ' or > '~')))
            throw new ArgumentException("Code 128 accepts at most 120 printable ASCII characters.");
        if (kind == BarcodeFormat.EAN_13 && (text.Length is not (12 or 13) || text.Any(c => !char.IsAsciiDigit(c))))
            throw new ArgumentException("EAN-13 needs 12 digits, or 13 digits with a valid check digit.");
        // PixelDataRenderer supplies raw BGRA. No System.Drawing adapter is used.
        // https://github.com/micjahn/ZXing.Net/blob/master/Source/lib/BarcodeWriter.PixelData.cs
        var writer = new BarcodeWriterPixelData { Format = kind,
            Options = new EncodingOptions { Width = size, Height = kind == BarcodeFormat.QR_CODE ? size : Math.Max(128, size / 3), Margin = 8, PureBarcode = true } };
        writer.Options.Hints[EncodeHintType.CHARACTER_SET] = "UTF-8";
        try
        {
            var result = writer.Write(text);
            if (result.Width < 1 || result.Height < 1 || result.Width > 2048 || result.Height > 2048 || result.Pixels.Length != (long)result.Width * result.Height * 4)
                throw new ArgumentException("The encoded barcode exceeds the image limit.");
            return new(result.Width, result.Height, result.Pixels);
        }
        catch (Exception ex) when (ex is WriterException or ArgumentException)
        { throw new ArgumentException("The text cannot be encoded with these barcode settings."); }
    }

    /// <summary>Decodes one code from RGB24. Input is limited to 2048 by 2048 pixels and exact buffer dimensions.</summary>
    public static BarcodePayload? Decode(byte[] rgb, int width, int height)
    {
        if (width < 1 || height < 1 || width > 2048 || height > 2048 || rgb.Length != (long)width * height * 3)
            throw new ArgumentException("Use an RGB24 image up to 2048 by 2048 pixels.");
        var reader = new BarcodeReaderGeneric { AutoRotate = true, Options = new DecodingOptions { TryHarder = true } };
        var result = reader.Decode(new RGBLuminanceSource(rgb, width, height, RGBLuminanceSource.BitmapFormat.RGB24));
        if (result is null) return null;
        if (result.Text.Length > 8192) throw new ArgumentException("The decoded barcode text exceeds its limit.");
        return new(result.BarcodeFormat.ToString(), result.Text);
    }
}
