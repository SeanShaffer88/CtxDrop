namespace CtxDrop.Core;

/// <summary>Shared image layout planning with plain value types.</summary>
public static partial class PixelOps
{
    /// <summary>Where each image lands in a combined picture: the canvas size and one rectangle per image.</summary>
    public sealed record CombinePlan(int Width, int Height, IReadOnlyList<Rectangle> Dests);

    /// <summary>
    /// The geometry of the combined image from sizes alone — no pixels decoded — so a batch handler can
    /// plan first and then load each image already shrunk to the rectangle it will fill.
    /// </summary>
    public static CombinePlan PlanCombine(IReadOnlyList<(int W, int H)> sizes, string layout, int gap = 0, int cell = 320)
    {
        if (sizes.Count == 0) throw new ArgumentException("No images.");
        const int MaxSide = 8000;
        List<Rectangle> placed = [];
        int width, height;
        switch (layout)
        {
            case "row":
            {
                int hgt = Math.Min(sizes.Max(s => s.H), MaxSide);
                int x = 0;
                foreach (var s in sizes)
                {
                    int w = Math.Max(1, (int)Math.Round(s.W * (double)hgt / s.H));
                    placed.Add(new Rectangle(x, 0, w, hgt));
                    x += w + gap;
                }
                (width, height) = (x - gap, hgt);
                break;
            }
            case "column":
            {
                int wid = Math.Min(sizes.Max(s => s.W), MaxSide);
                int y = 0;
                foreach (var s in sizes)
                {
                    int h = Math.Max(1, (int)Math.Round(s.H * (double)wid / s.W));
                    placed.Add(new Rectangle(0, y, wid, h));
                    y += h + gap;
                }
                (width, height) = (wid, y - gap);
                break;
            }
            default:
            {
                int cols = (int)Math.Ceiling(Math.Sqrt(sizes.Count));
                int rows = (int)Math.Ceiling(sizes.Count / (double)cols);
                for (int i = 0; i < sizes.Count; i++)
                {
                    var (w, h) = ImageOps.FitWithin(sizes[i].W, sizes[i].H, cell, cell);
                    if (w < cell && h < cell) (w, h) = Upscale(sizes[i].W, sizes[i].H, cell);
                    int cx = (i % cols) * (cell + gap), cy = (i / cols) * (cell + gap);
                    placed.Add(new Rectangle(cx + (cell - w) / 2, cy + (cell - h) / 2, w, h));
                }
                (width, height) = (cols * cell + (cols - 1) * gap, rows * cell + (rows - 1) * gap);
                break;
            }
        }
        // Keep the canvas within limits by scaling everything down together.
        double k = Math.Min(1.0, MaxSide / (double)Math.Max(width, height));
        var dests = placed.Select(r => new Rectangle(
            (int)(r.X * k), (int)(r.Y * k), Math.Max(1, (int)(r.Width * k)), Math.Max(1, (int)(r.Height * k)))).ToList();
        return new CombinePlan(Math.Max(1, (int)(width * k)), Math.Max(1, (int)(height * k)), dests);
    }

    static (int W, int H) Upscale(int w, int h, int box) =>
        w >= h ? (box, Math.Max(1, (int)Math.Round(h * (double)box / w))) : (Math.Max(1, (int)Math.Round(w * (double)box / h)), box);
}
