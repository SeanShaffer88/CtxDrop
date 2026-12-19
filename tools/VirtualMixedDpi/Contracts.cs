using System.Text.Json;

namespace VirtualMixedDpi;

internal sealed record Box(int Left, int Top, int Right, int Bottom)
{
    public bool Valid => Left >= -131072 && Top >= -131072 && Right <= 131072 && Bottom <= 131072 && Right > Left && Bottom > Top;
    public bool Contains(Box b) => Valid && b.Valid && b.Left >= Left && b.Top >= Top && b.Right <= Right && b.Bottom <= Bottom;
}
internal sealed record Display(string Id, Box Bounds, Box Work, uint Dpi);
internal sealed record Window(long Handle, uint Thread, long Owner, bool Child, string Monitor, uint Dpi, int Awareness, Box Bounds, Box? Frame);
internal sealed record Request(string RunId, string Checkpoint, int Pid, string StartUtc, string Image, string ImageSha256, string Output, int DelayMs = 0);
internal sealed record Receipt(string State, string Reason, string Origin, string RunId, string Checkpoint, string TimeUtc,
    string ToolSha256, string SourceSha256, int Pid, string StartUtc, string Image, string ImageSha256,
    bool Stable, bool Extended, List<Display> Displays, List<Window> Windows);
internal sealed record Verdict(string State, string Reason);

internal static class Policy
{
    public const int Limit = 4 * 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = false };
    public static void LocalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !System.Text.RegularExpressions.Regex.IsMatch(path, "^[A-Za-z]:[\\\\/]"))
            throw new InvalidDataException("Explicit local drive path required.");
        var full = Path.GetFullPath(path);
        if (full.Length > 240 || full.AsSpan(2).Contains(':')) throw new InvalidDataException("Device/stream or overlong path rejected.");
        for (var current = full; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Reparse path rejected.");
    }
    public static T Read<T>(string path)
    {
        LocalPath(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length > Limit) throw new InvalidDataException("Input exceeds 4 MiB.");
        return JsonSerializer.Deserialize<T>(file, Json) ?? throw new InvalidDataException("Empty input.");
    }
    public static void WriteNew<T>(string path, T value)
    {
        LocalPath(path);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (bytes.Length > Limit) throw new InvalidDataException("Output exceeds 4 MiB.");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
    }
    public static Verdict Evaluate(IReadOnlyList<Receipt> rows, IReadOnlySet<string> visual)
    {
        if (rows.Count is < 3 or > 64) return new("Blocked", "Provide 3 to 64 ordered checkpoints for an A-to-B-to-A transition.");
        var first = rows[0];
        DateTimeOffset previous = DateTimeOffset.MinValue;
        if (rows.Select(r => r.Checkpoint).Distinct(StringComparer.Ordinal).Count() != rows.Count) return new("Fail", "Duplicate checkpoint identity.");
        foreach (var r in rows)
        {
            if (r.Origin != "RuntimeVirtualBox") return new("Blocked", "Synthetic or unknown provenance cannot qualify runtime.");
            if (r.State != "Captured" || !r.Stable) return new("Blocked", "Failed or unstable capture.");
            if (r.RunId != first.RunId || r.Pid != first.Pid || r.StartUtc != first.StartUtc || r.Image != first.Image ||
                r.ImageSha256 != first.ImageSha256 || r.ToolSha256 != first.ToolSha256 || r.SourceSha256 != first.SourceSha256)
                return new("Fail", "Mixed run, process, image, tool or source identity.");
            if (!ValidHash(r.ImageSha256) || !ValidHash(r.ToolSha256) || !ValidHash(r.SourceSha256) ||
                !DateTimeOffset.TryParse(r.StartUtc, out var start) || !DateTimeOffset.TryParse(r.TimeUtc, out var time) || time < start)
                return new("Fail", "Invalid hash or timestamp identity.");
            if (time < previous || time - DateTimeOffset.Parse(first.TimeUtc) > TimeSpan.FromHours(24)) return new("Fail", "Stale or unordered checkpoint.");
            previous = time;
            if (!r.Extended || r.Displays.Count is < 2 or > 32) return new("Unsupported", "Two extended active displays are required.");
            if (r.Displays.Select(d => d.Id).Distinct().Count() != r.Displays.Count ||
                r.Displays.Select(d => d.Bounds).Distinct().Count() != r.Displays.Count)
                return new("Unsupported", "Mirrored or duplicate monitor identities.");
            if (r.Displays.Any(d => !d.Bounds.Valid || !d.Work.Valid || !d.Bounds.Contains(d.Work) || d.Dpi is < 48 or > 960))
                return new("Fail", "Invalid monitor bounds or DPI.");
            if (r.Displays.Select(d => d.Dpi).Distinct().Count() < 2) return new("Unsupported", "Effective guest DPI is equal.");
            if (r.Windows.Count is < 1 or > 512 || !r.Windows.Any(w => !w.Child)) return new("Blocked", "Missing or excessive owned windows.");
            foreach (var w in r.Windows)
            {
                var monitor = r.Displays.SingleOrDefault(d => d.Id == w.Monitor);
                if (monitor is null || !w.Bounds.Valid || w.Frame is { Valid: false } || w.Handle == 0)
                    return new("Fail", "Invalid window geometry or identity.");
                if (w.Awareness != 2 || w.Dpi != monitor.Dpi) return new("Fail", "Target awareness or DPI differs from measured monitor.");
                if (!w.Child && !monitor.Work.Contains(w.Frame ?? w.Bounds)) return new("Fail", "Top-level window extends outside monitor work area.");
            }
            if (!visual.Contains(r.Checkpoint)) return new("Incomplete", "Root visual readability review missing.");
        }
        // A single persistent owned HWND must move A-to-B-to-A. Popup recreation is not inferred.
        foreach (var w in first.Windows.Where(w => !w.Child))
        {
            var middle = rows.Skip(1).Take(rows.Count - 2).SelectMany(r => r.Windows).FirstOrDefault(x => x.Handle == w.Handle && x.Monitor != w.Monitor && x.Dpi != w.Dpi);
            var last = rows[^1].Windows.FirstOrDefault(x => x.Handle == w.Handle && x.Monitor == w.Monitor && x.Dpi == w.Dpi);
            if (middle is not null && last is not null) return new("Pass", "Consistent virtual mixed-DPI A-to-B-to-A evidence with visual checkpoints; per-surface matrix remains separate.");
        }
        return new("Blocked", "No persistent owned window completed A-to-B-to-A.");
    }
    public static bool ValidHash(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
