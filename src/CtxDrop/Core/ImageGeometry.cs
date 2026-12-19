namespace CtxDrop.Core;

/// <summary>Shared image size and naming rules; no codec or window dependency.</summary>
public static partial class ImageOps
{
    internal static int DefaultWebpQuality(Settings settings) => RequiresExternalCodec ? settings.JpegQuality : 85;
    internal static int WebpConversionQuality(JobContext context) =>
        Math.Clamp(context.Int("quality", DefaultWebpQuality(context.Settings)), 0, 100);

    /// <summary>Formats supported by the native Windows metadata action and the portable codec adapter.</summary>
    public static bool CanStripMetadata(InputItem item) => item.Format is "png" or "jpeg" or "gif" or "bmp" or "tiff" or "ico";
    public static bool RequiresExternalCodec =>
#if CTXDROP_PORTABLE
        true;
#else
        false;
#endif
    /// <summary>Fits (w,h) inside (maxW,maxH) keeping aspect; never upscales. 0 means unbounded.</summary>
    public static (int W, int H) FitWithin(int w, int h, int maxW, int maxH)
    {
        double s = 1;
        if (maxW > 0) s = Math.Min(s, (double)maxW / w);
        if (maxH > 0) s = Math.Min(s, (double)maxH / h);
        return (Math.Max(1, (int)Math.Round(w * s)), Math.Max(1, (int)Math.Round(h * s)));
    }

    public static (int W, int H) ScalePercent(int w, int h, double percent) =>
        (Math.Max(1, (int)Math.Round(w * percent / 100)), Math.Max(1, (int)Math.Round(h * percent / 100)));

    /// <summary>The format "keep format" operations write: the input's own when GDI+ can encode it, otherwise PNG.</summary>
    public static string KeepFormat(InputItem i) => i.Format is "png" or "jpeg" or "bmp" or "gif" or "tiff" ? i.Format : "png";

    public static string KeepExt(InputItem i) => KeepFormat(i) == i.Format ? i.Ext : ".png";

    public static string ExtFor(string fmt) => fmt switch
    {
        "png" => ".png", "jpeg" => ".jpg", "webp" => ".webp", "bmp" => ".bmp",
        "gif" => ".gif", "tiff" => ".tif", "ico" => ".ico",
        _ => throw new ArgumentException($"Unknown image format {fmt}"),
    };

}
