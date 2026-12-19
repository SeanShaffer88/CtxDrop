using System.Text;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Bounded subtitle drift correction, independent of the existing constant-shift action.</summary>
internal static partial class SubtitleRetime
{
    internal const int MaxCues = 20_000;
    const int MaxLines = 120_000;
    const long MaxTimestamp = 3_599_999_999; // 999:59:59.999

    internal sealed record Result(string Text, int Kept, int Dropped, int Clamped);

    [GeneratedRegex(@"\A[ \t]*(?<start>[0-9]{2,3}:[0-9]{2}:[0-9]{2},[0-9]{3})[ \t]+-->[ \t]+(?<end>[0-9]{2,3}:[0-9]{2}:[0-9]{2},[0-9]{3})[ \t]*\z")]
    private static partial Regex SrtTiming();

    [GeneratedRegex(@"\A[ \t]*(?<start>(?:[0-9]{2,3}:)?[0-9]{2}:[0-9]{2}\.[0-9]{3})[ \t]+-->[ \t]+(?<end>(?:[0-9]{2,3}:)?[0-9]{2}:[0-9]{2}\.[0-9]{3})(?<settings>[ \t].*)?\z")]
    private static partial Regex VttTiming();

    [GeneratedRegex(@"<[0-9]+:[0-9]{2}(?::[0-9]{2})?\.[0-9]{3}>")]
    private static partial Regex InlineVttTiming();

    internal static Result Apply(string input, bool vtt, decimal scale, decimal offset, CancellationToken ct,
        int maxCues = MaxCues)
    {
        ct.ThrowIfCancellationRequested();
        if (input.Length > Handlers.PlainTextConversionMaxBytes)
            throw new ToolException("Use a subtitle file that is 4 MiB or smaller.");
        if (scale is < 25 or > 400 || offset is < -3600 or > 3600)
            throw new ToolException("Use a timing scale from 25 to 400 percent and an offset from -3600 to 3600 seconds.");

        for (int i = 0, breaks = 0; i < input.Length; i++)
        {
            if ((i & 4095) == 0) ct.ThrowIfCancellationRequested();
            if ((input[i] == '\n' || (input[i] == '\r' && (i + 1 == input.Length || input[i + 1] != '\n')))
                && ++breaks >= MaxLines)
                throw new ToolException("The subtitle file has too many lines. No output was saved.");
        }
        var lines = input.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var output = new StringBuilder(input.Length);
        int cursor = 0, cues = 0, kept = 0, dropped = 0, clamped = 0;
        if (vtt)
        {
            if (!IsNamedBlock(lines[0], "WEBVTT"))
                throw InvalidCue(1, "The WEBVTT header is required.");
            while (cursor < lines.Length && !string.IsNullOrWhiteSpace(lines[cursor]))
            {
                if (lines[cursor].Contains("-->", StringComparison.Ordinal))
                    throw InvalidCue(cursor + 1, "Separate the WEBVTT header from the first cue.");
                if (lines[cursor].TrimStart().StartsWith("X-TIMESTAMP-MAP", StringComparison.OrdinalIgnoreCase))
                    throw InvalidCue(cursor + 1, "This action does not support WebVTT timestamp maps.");
                output.Append(lines[cursor++]).Append('\n');
            }
            output.Append('\n');
        }
        while (cursor < lines.Length)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(lines[cursor])) { cursor++; continue; }
            int first = cursor, endOfBlock = first + 1;
            while (endOfBlock < lines.Length && !string.IsNullOrWhiteSpace(lines[endOfBlock]))
            {
                if ((endOfBlock & 255) == 0) ct.ThrowIfCancellationRequested();
                endOfBlock++;
            }
            cursor = endOfBlock;
            string label = lines[first];
            if (vtt && (IsNamedBlock(label, "NOTE") || label is "STYLE" or "REGION"))
            {
                if (label is "STYLE" or "REGION" && cues > 0)
                    throw InvalidCue(first + 1, "Put STYLE and REGION blocks before the first cue.");
                for (int i = first; i < endOfBlock; i++) output.Append(lines[i]).Append('\n');
                output.Append('\n');
                continue;
            }
            if (++cues > maxCues)
                throw new ToolException("The subtitle file has too many cues. No output was saved.");

            int timingIndex;
            if (vtt)
            {
                timingIndex = label.Contains("-->", StringComparison.Ordinal) ? first : first + 1;
            }
            else
            {
                var number = label.Trim();
                if (number.Length == 0 || number.Any(c => !char.IsAsciiDigit(c)))
                    throw InvalidCue(first + 1, "An SRT cue must start with a number.");
                timingIndex = first + 1;
            }
            if (timingIndex >= endOfBlock - 1)
                throw InvalidCue(timingIndex + 1, "The cue needs a timing line and text.");
            var stamps = (vtt ? VttTiming() : SrtTiming()).Match(lines[timingIndex]);
            if (!stamps.Success || !TryMilliseconds(stamps.Groups["start"].Value, out long start) ||
                !TryMilliseconds(stamps.Groups["end"].Value, out long end) || end <= start)
                throw InvalidCue(timingIndex + 1, "Use a valid start and a later end time.");
            if (vtt && (stamps.Groups["settings"].Value.Contains("-->", StringComparison.Ordinal) ||
                Enumerable.Range(timingIndex + 1, endOfBlock - timingIndex - 1)
                    .Any(i => InlineVttTiming().IsMatch(lines[i]))))
                throw InvalidCue(timingIndex + 1, "This action does not support inline WebVTT cue timestamps.");

            long newEnd = Adjust(end, scale, offset), newStart = Adjust(start, scale, offset);
            if (newEnd <= 0) { dropped++; continue; }
            if (newEnd > MaxTimestamp)
                throw InvalidCue(timingIndex + 1, "The changed cue exceeds 999:59:59.999.");
            if (newStart < 0) { clamped++; newStart = 0; }
            if (newEnd <= newStart)
                throw InvalidCue(timingIndex + 1, "This scale makes the cue shorter than one millisecond.");
            kept++;
            if (!vtt) output.Append(kept.ToString(CultureInfo.InvariantCulture)).Append('\n');
            else if (timingIndex != first) output.Append(label).Append('\n');
            output.Append(Stamp(newStart, vtt)).Append(" --> ").Append(Stamp(newEnd, vtt))
                .Append(stamps.Groups["settings"].Value).Append('\n');
            for (int i = timingIndex + 1; i < endOfBlock; i++) output.Append(lines[i]).Append('\n');
            output.Append('\n');
        }
        if (cues == 0) throw new ToolException("The subtitle file contains no timed cues. No output was saved.");
        return new(output.ToString(), kept, dropped, clamped);
    }

    internal static bool TryReadParams(string scaleText, string offsetText, out decimal scale, out decimal offset)
    {
        bool scaleOk = decimal.TryParse(scaleText.Length == 0 ? "100" : scaleText, NumberStyles.Float,
            CultureInfo.InvariantCulture, out scale);
        bool offsetOk = decimal.TryParse(offsetText.Length == 0 ? "0" : offsetText, NumberStyles.Float,
            CultureInfo.InvariantCulture, out offset);
        return scaleOk && offsetOk && scale is >= 25 and <= 400 && offset is >= -3600 and <= 3600;
    }

    static bool IsNamedBlock(string line, string key) => line.Equals(key, StringComparison.Ordinal) ||
        (line.StartsWith(key, StringComparison.Ordinal) && line.Length > key.Length && line[key.Length] is ' ' or '\t');

    static bool TryMilliseconds(string stamp, out long result)
    {
        var fields = stamp.Split(':');
        long hours = fields.Length == 3 ? Parse(fields[0]) : 0;
        long minutes = Parse(fields[^2]);
        var seconds = fields[^1].AsSpan();
        long sec = Parse(seconds[..2]), ms = Parse(seconds[3..]);
        result = ((hours * 60 + minutes) * 60 + sec) * 1000 + ms;
        return minutes < 60 && sec < 60;
    }

    static int Parse(ReadOnlySpan<char> value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);

    static long Adjust(long ms, decimal scale, decimal offset) =>
        (long)Math.Round(ms * scale / 100 + offset * 1000, MidpointRounding.AwayFromZero);

    static string Stamp(long ms, bool vtt) => FormattableString.Invariant(
        $"{ms / 3_600_000:D2}:{ms / 60_000 % 60:D2}:{ms / 1000 % 60:D2}{(vtt ? '.' : ',')}{ms % 1000:D3}");

    static ToolException InvalidCue(int line, string reason) =>
        new(FormattableString.Invariant($"Cannot change subtitle timing at line {line}. {reason} No output was saved."));
}

internal static partial class Handlers
{
    internal static async Task RetimeSubtitles(JobContext c, CancellationToken ct)
    {
        if (!SubtitleRetime.TryReadParams(c.Str("timing_scale"), c.Str("timing_offset"), out var percent, out var offset))
            throw new ToolException("Use a timing scale from 25 to 400 percent and an offset from -3600 to 3600 seconds.");
        if (percent == 100 && offset == 0) { c.Skip("The timing does not change."); return; }
        var text = await ReadPlainTextForConversion(c, ct, "subtitle").ConfigureAwait(false);
        var result = SubtitleRetime.Apply(text, c.Item.Ext == ".vtt", percent, offset, ct);
        if (result.Kept == 0) { c.Skip("Every cue ends at or before zero. No output was saved."); return; }
        await WriteText(c.NewSuffixed("_retimed", c.Item.Ext), result.Text, ct).ConfigureAwait(false);
        c.Message = FormattableString.Invariant($"Changed timing for {result.Kept} cues. {result.Dropped} removed and {result.Clamped} started at zero.");
    }
}
