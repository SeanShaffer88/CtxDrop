namespace CtxDrop.Core;

/// <summary>The winning fit: an encode at this size (and quality, for lossy formats) lands under the limit.</summary>
public sealed record ImageFitResult(int Width, int Height, int Quality, long Bytes);

/// <summary>
/// The search behind "shrink to a set size": try the picture at full size first, then step
/// the dimensions down until a copy fits under the byte limit. Lossy formats (JPEG, WebP)
/// get a binary search over quality at each size — the highest quality that still fits —
/// because encoded size grows with quality. PNG has no quality dial, so it only steps down.
/// The search is pure: the caller supplies the encode-and-measure step, so the logic is
/// testable without a window or a real encoder. The steps are bounded, so it always ends.
/// </summary>
public static class ImageFit
{
    /// <summary>The roughest quality the search will accept before it shrinks the picture instead.</summary>
    public const int MinQuality = 10;

    /// <summary>The best quality the search will pick; past this the bytes buy almost nothing.</summary>
    public const int MaxQuality = 95;

    /// <summary>Each scale step multiplies both dimensions by this.</summary>
    public const double ScaleFactor = 0.85;

    /// <summary>The last scale step tried (step 0 is the original size), so at most seven sizes.</summary>
    public const int MaxScaleSteps = 6;

    /// <summary>The size at a scale step: step 0 is the original, each step multiplies by <see cref="ScaleFactor"/>.</summary>
    public static (int W, int H) ScaledSize(int w, int h, int step)
    {
        double s = Math.Pow(ScaleFactor, step);
        return (Math.Max(1, (int)Math.Round(w * s)), Math.Max(1, (int)Math.Round(h * s)));
    }

    /// <param name="encodeSize">Encodes at (width, height, quality) and returns the byte size.
    /// Quality is meaningless for lossless formats and ignored there. Sizes must not shrink
    /// as quality grows — real encoders hold to this closely enough, and the caller proves
    /// the final file before calling the run done.</param>
    /// <returns>The first fit found (largest size, then highest quality), or null when nothing fits.</returns>
    public static async Task<ImageFitResult?> FitAsync(int width, int height, long limitBytes, bool lossy,
        Func<int, int, int, Task<long>> encodeSize, CancellationToken ct)
    {
        var prev = (0, 0);
        for (int step = 0; step <= MaxScaleSteps; step++)
        {
            ct.ThrowIfCancellationRequested();
            var (w, h) = ScaledSize(width, height, step);
            if ((w, h) == prev) break; // the rounding floor: smaller steps would change nothing
            prev = (w, h);

            if (!lossy)
            {
                long bytes = await encodeSize(w, h, 0).ConfigureAwait(false);
                if (bytes <= limitBytes) return new ImageFitResult(w, h, 0, bytes);
                continue;
            }

            long floor = await encodeSize(w, h, MinQuality).ConfigureAwait(false);
            if (floor > limitBytes) continue; // even the roughest encode at this size is too big

            // Invariant: quality lo fits. Raise lo to the highest quality that still fits.
            int lo = MinQuality, hi = MaxQuality;
            long best = floor;
            while (lo < hi)
            {
                ct.ThrowIfCancellationRequested();
                int mid = lo + (hi - lo + 1) / 2;
                long bytes = await encodeSize(w, h, mid).ConfigureAwait(false);
                if (bytes <= limitBytes) { lo = mid; best = bytes; }
                else hi = mid - 1;
            }
            return new ImageFitResult(w, h, lo, best);
        }
        return null;
    }
}
