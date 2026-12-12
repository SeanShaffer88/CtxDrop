namespace CtxDrop.Domain;

/// <summary>A representative RGB color with its sample share.</summary>
public sealed record PaletteColor(string Hex, int Samples, double Share);

/// <summary>Deterministic five-bit RGB histogram over a bounded RGB24 sample, with mean colors per bin.</summary>
public static class ColorPalette
{
    /// <summary>Returns up to sixteen dominant colors. At most 262144 pixels may be supplied.</summary>
    public static IReadOnlyList<PaletteColor> Extract(ReadOnlySpan<byte> rgb, int count = 8)
    {
        if (rgb.Length == 0 || rgb.Length % 3 != 0 || rgb.Length > 262144 * 3) throw new ArgumentException("Use 1 to 262144 RGB24 pixels.");
        if (count is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(count));
        var bins = new Dictionary<int, (int Count, long R, long G, long B)>();
        for (int i = 0; i < rgb.Length; i += 3)
        {
            int key = (rgb[i] >> 3) << 10 | (rgb[i + 1] >> 3) << 5 | rgb[i + 2] >> 3;
            var old = bins.GetValueOrDefault(key);
            bins[key] = (old.Count + 1, old.R + rgb[i], old.G + rgb[i + 1], old.B + rgb[i + 2]);
        }
        int total = rgb.Length / 3;
        return bins.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key).Take(count).Select(kv =>
        {
            var v = kv.Value;
            var hex = $"#{v.R / v.Count:X2}{v.G / v.Count:X2}{v.B / v.Count:X2}";
            return new PaletteColor(hex, v.Count, (double)v.Count / total);
        }).ToArray();
    }
}
