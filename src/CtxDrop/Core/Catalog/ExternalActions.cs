namespace CtxDrop.Core;

/// <summary>
/// Turns an external-CLI <see cref="ActionDescriptor"/> into a runnable <see cref="DropAction"/>.
/// Execution goes through the normal pipeline - <see cref="JobRunner"/> reserves the output,
/// the tool writes the temp path, and the result is only committed on success - and FFmpeg
/// rows run through <see cref="Ffmpeg.RunAsync"/> (itself built on ProcessRunner), so progress,
/// the stall watchdog and cancellation behave exactly like the hand-written actions.
/// </summary>
public static class ExternalActions
{
    /// <summary>Creates the registry action for one external descriptor.</summary>
    public static DropAction Create(ActionDescriptor d, FileKind kind)
    {
        return new DropAction
        {
            Id = d.Id,
            Title = d.DisplayName,
            Section = d.Category,
            Descriptor = d,
            Accepts = i => i.Readable && i.Size > 0 && i.Kind == kind
                && (d.InputExtensions.Contains("*") || d.InputExtensions.Contains(i.Ext))
                && !string.Equals("." + d.OutputExtension, i.Ext, StringComparison.OrdinalIgnoreCase),
            NeedsFfmpeg = _ => d.Requires == Capability.Ffmpeg,
            NeedsOffice = d.Requires == Capability.LibreOffice,
            Run = (c, ct) => RunAsync(d, c, ct),
        };
    }

    private static async Task RunAsync(ActionDescriptor d, JobContext c, CancellationToken ct)
    {
        if (d.Requires != Capability.Ffmpeg)
            throw new ToolException($"'{d.DisplayName}' needs {d.Requires}, which this executor doesn't run yet.");
        var output = c.NewOutput("." + d.OutputExtension, "_converted");
        var argv = ActionTemplate.Resolve(d, c.Item.Path, output.TempPath, c.Params);
        // Ffmpeg.RunAsync adds its own prefix (-hide_banner -nostdin -y -progress ...).
        await Ffmpeg.RunAsync(c.FfmpegExe, argv, c.Progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The descriptor rows added by the catalog overlay. Both use the Opus codec path that
    /// <see cref="FfArgs.AudioCodec"/> already supported but no menu action exposed.
    /// </summary>
    public static IReadOnlyList<ActionDescriptor> ExtraRows { get; } =
    [
        new("audio.opus", "Convert to OPUS", Sections.Audio, "media",
            [".mp3", ".wav", ".flac", ".ogg", ".oga", ".m4a", ".m4b", ".aac", ".wma", ".aif", ".aiff", ".mka", ".weba"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "{opt.bitrate:128k}", "{out}"],
            OutputExtension: "opus", Subcategory: "Convert"),
        new("video.opus", "Extract audio (OPUS)", Sections.Video, "media",
            [".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".flv", ".mpg", ".mpeg", ".m2ts", ".mts"],
            Capability.Ffmpeg, ActionKind.ExternalCli,
            Argv: ["-i", "{in}", "-map", "0:a:0", "-vn", "-c:a", "libopus", "-b:a", "{opt.bitrate:128k}", "{out}"],
            OutputExtension: "opus", Subcategory: "Extract"),
    ];
}
