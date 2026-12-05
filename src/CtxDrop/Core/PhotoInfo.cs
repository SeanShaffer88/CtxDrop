using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CtxDrop.Core;

/// <summary>
/// The photo details image actions carry from the source to a JPG or TIFF result: when it was taken, the camera and
/// lens, exposure, author, copyright and caption. Left out on purpose: GPS location, maker notes and serial numbers
/// (they can identify a person or a device), the embedded thumbnail (it would show the old picture), sizes (they
/// change), and orientation (it's already applied to the pixels, so writing it again would turn the photo twice).
/// </summary>
public static class PhotoInfo
{
    public static readonly IReadOnlySet<int> Kept = new HashSet<int>
    {
        0x010E, // ImageDescription
        0x010F, // Make
        0x0110, // Model
        0x0132, // DateTime (modified)
        0x013B, // Artist
        0x8298, // Copyright
        0x829A, // ExposureTime
        0x829D, // FNumber
        0x8822, // ExposureProgram
        0x8827, // ISO
        0x9003, // DateTimeOriginal (taken)
        0x9004, // DateTimeDigitized
        0x9010, 0x9011, 0x9012, // OffsetTime, OffsetTimeOriginal, OffsetTimeDigitized (time zone)
        0x9204, // ExposureBias
        0x9207, // MeteringMode
        0x9209, // Flash
        0x920A, // FocalLength
        0x9290, 0x9291, 0x9292, // SubSecTime*
        0xA402, // ExposureMode
        0xA403, // WhiteBalance
        0xA405, // FocalLengthIn35mmFilm
        0xA406, // SceneCaptureType
        0xA433, // LensMake
        0xA434, // LensModel
    };

    /// <summary>The kept details of an image file, from its header (the pixels aren't decoded). Empty when there are none or it can't be read.</summary>
    public static IReadOnlyList<PropertyItem> Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            return [.. img.PropertyItems.Where(p => Kept.Contains(p.Id))];
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Puts the details on an image about to be saved; the JPEG and TIFF encoders write them out.</summary>
    public static void Apply(Image img, IReadOnlyList<PropertyItem>? items)
    {
        if (items is null) return;
        foreach (var p in items)
        {
            try { img.SetPropertyItem(p); }
            catch (Exception ex) when (ex is ArgumentException or ExternalException) { } // one odd tag mustn't fail the save
        }
    }
}
