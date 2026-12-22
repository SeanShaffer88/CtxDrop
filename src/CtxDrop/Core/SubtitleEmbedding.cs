using System.Buffers.Binary;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Protects the two inputs of the deliberately narrow MP4 timed-text embedding route.</summary>
internal static class SubtitleEmbedding
{
    internal const string ActionId = "video.subs.embed";
    internal const long MaxVideoBytes = 256L * 1024 * 1024;
    internal const long MaxSubtitleBytes = 2L * 1024 * 1024;
    internal const string SelectionDescription = "exactly one local MP4 (up to 256 MiB) and one UTF-8 SRT or VTT (up to 2 MiB)";

    internal static bool Accepts(InputItem item) => item.Readable && !item.CloudOnly && item.Size > 0 &&
        ((item.Ext == ".mp4" && item.Kind == FileKind.Video && item.Size <= MaxVideoBytes)
        || (item.Ext is ".srt" or ".vtt" && item.Size <= MaxSubtitleBytes));

    internal static string? CheckSelection(IReadOnlyList<InputItem> items) =>
        items.Count == 2 && items.All(Accepts) && items.Count(i => i.Ext == ".mp4") == 1
        && items.Count(i => i.Ext is ".srt" or ".vtt") == 1 ? null : "needs " + SelectionDescription;

    internal static string ValidateInput(SubtitleInputRole role, WindowsRestoreHandle input, string extension, CancellationToken ct)
    {
        if (role == SubtitleInputRole.Mp4Video)
        {
            if (!extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) || input.ReadableLength < 16)
                throw new ToolException("Subtitle embedding requires an ordinary MP4 with a supported ftyp signature.");
            byte[] header = new byte[16]; input.ReadAt(0, header);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(header);
            string brand = Encoding.ASCII.GetString(header, 8, 4);
            if (!header.AsSpan(4, 4).SequenceEqual("ftyp"u8) || size < 16 || size > 4096 || size > input.ReadableLength
                || size % 4 != 0 || brand is not ("isom" or "iso2" or "mp41" or "mp42" or "avc1" or "M4V "))
                throw new ToolException("Subtitle embedding refuses unsupported MP4 container signatures, playlists and protocol inputs.");
            return "mov";
        }
        bool vtt = extension.Equals(".vtt", StringComparison.OrdinalIgnoreCase);
        if (!vtt && !extension.Equals(".srt", StringComparison.OrdinalIgnoreCase))
            throw new ToolException("Only UTF-8 SRT or VTT timed cues are supported; ASS and other subtitle formats are refused.");
        byte[] bytes = new byte[checked((int)input.ReadableLength)]; input.ReadAt(0, bytes);
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { throw new ToolException("Subtitles must contain valid UTF-8 timed cues."); }
        if (text.StartsWith('\uFEFF')) text = text[1..];
        if (text.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t')))
            throw new ToolException("Subtitles contain unsupported control characters.");
        if (vtt && text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Any(line => line is "STYLE" or "REGION"))
            throw new ToolException("WebVTT STYLE and REGION resource blocks are not supported for embedding.");
        var validated = SubtitleRetime.Apply(text, vtt, 100, 0, ct);
        if (validated.Kept == 0) throw new ToolException("Subtitles need at least one valid timed cue.");
        return vtt ? "webvtt" : "srt";
    }

    internal static async Task RunAsync(JobContext context, CancellationToken ct)
    {
        if (CheckSelection(context.Items) is { } reason) throw new ToolException(reason);
        var video = context.Items.Single(i => i.Ext == ".mp4");
        var subtitle = context.Items.Single(i => i.Ext is ".srt" or ".vtt");
        using var stagedVideo = await ExternalActionInput.CreateSubtitleAsync(SubtitleInputRole.Mp4Video, video.Path, ct).ConfigureAwait(false);
        using var stagedSubtitle = await ExternalActionInput.CreateSubtitleAsync(SubtitleInputRole.TimedSubtitle, subtitle.Path, ct,
            distinctFrom: stagedVideo.SourceIdentity).ConfigureAwait(false);
        var output = context.NewOutputIn(video.Dir, video.Stem + "_subbed", ".mp4");
        string[] args = ["-protocol_whitelist", "file", "-f", "mov", "-enable_drefs", "0", "-use_absolute_path", "0", "-i", stagedVideo.Path,
            "-protocol_whitelist", "file", "-f", stagedSubtitle.SubtitleDemuxer!, "-i", stagedSubtitle.Path,
            "-map", "0", "-map", "1", "-c:v", "copy", "-c:a", "copy", "-c:s", "mov_text", output.TempPath];
        await Ffmpeg.RunAsync(context.FfmpegExe, args, context.Progress, ct, null,
            new ProcessLimits(TimeSpan.FromMinutes(2), 1024 * 1024, 64 * 1024)).ConfigureAwait(false);
    }
}
