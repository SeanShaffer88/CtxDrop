namespace CtxDrop.Core;

/// <summary>
/// The sample step: for the few actions whose result is hard to judge from the
/// settings alone (image resize, shrink to a set size, video trim, the GIF
/// makers), a multi-file run in the picker can run one file first and show what
/// came out before the rest follow. The offer decision, the preview-kind
/// decision and the facts line live here; the picker (MenuForm) owns the phase
/// itself. Chains, watch rules, the CLI and MCP never offer it — they run
/// whole batches, as before.
/// </summary>
public static class SampleFlow
{
    /// <summary>True when the picker offers the sample step: the action can show
    /// a sample, and the run has at least two files, so a rest exists to decide on.</summary>
    public static bool ShouldOffer(DropAction action, int targetCount) =>
        action.SampleCapable && targetCount >= 2;

    /// <summary>How the sample step shows one result: a still picture, an
    /// animated GIF in motion, or a video that plays.</summary>
    public enum Kind { Picture, Gif, Video }

    /// <summary>The preview kind for one produced file. The output decides: a
    /// GIF shows as a GIF, from a picture action or a video action alike; any
    /// other output of a picture action is a still picture, and any other
    /// output of a video action is a video.</summary>
    public static Kind KindFor(FileKind inputKind, string outputPath) =>
        Path.GetExtension(outputPath).Equals(".gif", StringComparison.OrdinalIgnoreCase) ? Kind.Gif
        : inputKind == FileKind.Image ? Kind.Picture : Kind.Video;

    /// <summary>A duration as m:ss, or h:mm:ss past an hour.</summary>
    public static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return t.TotalHours >= 1
            ? FormattableString.Invariant($"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}")
            : FormattableString.Invariant($"{t.Minutes}:{t.Seconds:00}");
    }

    static string Dims((int W, int H)? size) => size is { } v ? $"{v.W}×{v.H}" : "";

    static string JoinFacts(params string[] parts) =>
        string.Join(" · ", parts.Where(p => p.Length > 0));

    /// <summary>The image sample's facts line: the input name, an arrow, the output
    /// name, then the before facts and the after facts — pixel size and file size
    /// on each side, a side's pixel size left out when it could not be read.</summary>
    public static string ImageFacts(string inputName, string outputName,
        (int W, int H)? inputSize, long inputBytes, (int W, int H)? outputSize, long outputBytes) =>
        Loc.F("sample.factsImage", "{0} → {1} · {2} → {3}", inputName, outputName,
            JoinFacts(Dims(inputSize), Fmt.Bytes(inputBytes)),
            JoinFacts(Dims(outputSize), Fmt.Bytes(outputBytes)));

    /// <summary>The video sample's facts line: the same shape as the image line,
    /// with duration and resolution ahead of the file size on each side; a fact the
    /// probe could not give is left out.</summary>
    public static string VideoFacts(string inputName, string outputName,
        double? inputSeconds, (int W, int H)? inputSize, long inputBytes,
        double? outputSeconds, (int W, int H)? outputSize, long outputBytes) =>
        Loc.F("sample.factsVideo", "{0} → {1} · {2} → {3}", inputName, outputName,
            JoinFacts(inputSeconds is { } si ? Duration(si) : "", Dims(inputSize), Fmt.Bytes(inputBytes)),
            JoinFacts(outputSeconds is { } so ? Duration(so) : "", Dims(outputSize), Fmt.Bytes(outputBytes)));
}
