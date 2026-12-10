using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// Lossless metadata removal: drops EXIF/XMP/IPTC/comment segments from JPEG and text/EXIF
/// chunks from PNG without touching pixel data. Keeps color profiles (ICC) and the Adobe
/// segment, which change how colors decode.
/// </summary>
public static class MetadataStripper
{
    public static byte[] StripJpeg(ReadOnlySpan<byte> src)
    {
        if (src.Length < 4 || src[0] != 0xFF || src[1] != 0xD8) throw new ToolException("Not a valid JPEG file.");
        var o = new MemoryStream(src.Length);
        o.Write(src[..2]);
        int i = 2;
        bool inScan = false;

        while (i < src.Length)
        {
            if (inScan)
            {
                // Entropy-coded data: FF 00 is stuffing and FF D0-D7 are restart markers; anything else is a real marker.
                int j = i;
                while (j + 1 < src.Length && !(src[j] == 0xFF && src[j + 1] != 0x00 && (src[j + 1] < 0xD0 || src[j + 1] > 0xD7)))
                    j++;
                if (j + 1 >= src.Length) { o.Write(src[i..]); return o.ToArray(); }
                o.Write(src[i..j]);
                i = j;
                inScan = false;
                continue;
            }

            if (src[i] != 0xFF) throw new ToolException("The JPEG file is damaged (unexpected data between segments).");
            int m = i;
            while (m < src.Length && src[m] == 0xFF) m++; // fill bytes
            if (m >= src.Length) break;
            byte marker = src[m];

            if (marker == 0xD9) { o.Write([0xFF, 0xD9]); return o.ToArray(); } // EOI: drop anything after it (MPF thumbnails carry EXIF too)
            if (marker is >= 0xD0 and <= 0xD7 or 0x01) { o.Write([0xFF, marker]); i = m + 1; continue; }
            if (m + 2 >= src.Length) throw new ToolException("The JPEG file is not complete.");

            int len = (src[m + 1] << 8) | src[m + 2];
            int end = m + 1 + len;
            if (len < 2 || end > src.Length) throw new ToolException("A JPEG segment is damaged.");

            var payload = src[(m + 3)..end];
            if (!DropSegment(marker, payload))
            {
                o.Write([0xFF, marker]);
                o.Write(src[(m + 1)..end]);
            }
            i = end;
            if (marker == 0xDA) inScan = true;
        }
        return o.ToArray();
    }

    static bool DropSegment(byte marker, ReadOnlySpan<byte> payload) => marker switch
    {
        0xE1 => true,                                   // EXIF, XMP
        0xE2 => payload.StartsWith("MPF\0"u8),          // multi-picture index (keep ICC_PROFILE)
        0xEE => false,                                  // Adobe: color transform
        >= 0xE3 and <= 0xEF => true,                    // other APPn incl. IPTC (APP13)
        0xFE => true,                                   // comments
        _ => false,
    };

    static readonly byte[] PngSig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static byte[] StripPng(ReadOnlySpan<byte> src)
    {
        if (src.Length < 8 || !src[..8].SequenceEqual(PngSig)) throw new ToolException("Not a valid PNG file.");
        var o = new MemoryStream(src.Length);
        o.Write(src[..8]);
        int i = 8;
        while (i + 12 <= src.Length)
        {
            uint len = (uint)(src[i] << 24 | src[i + 1] << 16 | src[i + 2] << 8 | src[i + 3]);
            long total = 12L + len;
            if (i + total > src.Length) throw new ToolException("A PNG chunk is damaged.");
            var type = Encoding.ASCII.GetString(src.Slice(i + 4, 4));
            if (type is not ("tEXt" or "zTXt" or "iTXt" or "eXIf" or "tIME"))
                o.Write(src.Slice(i, (int)total));
            i += (int)total;
            if (type == "IEND") break;
        }
        return o.ToArray();
    }
}
