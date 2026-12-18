using System.Text;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    // This direct native route needs no optional document engine.
    internal const int PlainTextMarkdownMaxBytes = 4 * 1024 * 1024;
    static readonly UTF8Encoding StrictMarkdownUtf8 = new(false, true);
    static readonly UnicodeEncoding StrictMarkdownUtf16Le = new(false, true, true);
    static readonly UnicodeEncoding StrictMarkdownUtf16Be = new(true, true, true);

    internal static bool AcceptsPlainTextMarkdown(InputItem item) =>
        item.Readable && !item.CloudOnly && item.Kind == FileKind.Text && item.Ext == ".txt" &&
        item.Size is >= 0 and <= PlainTextMarkdownMaxBytes;

    internal static async Task PlainTextToMarkdown(JobContext context, CancellationToken ct)
    {
        using var input = new FileStream(context.Item.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
            16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        long length = input.Length;
        if (length > PlainTextMarkdownMaxBytes)
            throw new ToolException("Use a TXT file that is 4 MiB or smaller.");
        var bytes = new byte[(int)length];
        await input.ReadExactlyAsync(bytes.AsMemory(), ct).ConfigureAwait(false);
        if (input.ReadByte() != -1)
            throw new ToolException("The TXT file changed during conversion. Try again after it stops changing.");
        var markdown = LiteralMarkdown(DecodePlainTextForMarkdown(bytes), ct);
        ct.ThrowIfCancellationRequested();
        await WriteText(context.NewOutput(".md", "_converted"), markdown, ct).ConfigureAwait(false);
    }

    internal static string DecodePlainTextForMarkdown(ReadOnlySpan<byte> input)
    {
        Encoding encoding = StrictMarkdownUtf8;
        if (input.StartsWith(new byte[] { 0xff, 0xfe, 0, 0 }) ||
            input.StartsWith(new byte[] { 0, 0, 0xfe, 0xff }))
            throw new ToolException("UTF-32 TXT is not supported. Save the source as UTF-8 first.");
        if (input.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) input = input[3..];
        else if (input.StartsWith(new byte[] { 0xff, 0xfe })) { encoding = StrictMarkdownUtf16Le; input = input[2..]; }
        else if (input.StartsWith(new byte[] { 0xfe, 0xff })) { encoding = StrictMarkdownUtf16Be; input = input[2..]; }
        try { return encoding.GetString(input); }
        catch (DecoderFallbackException)
        {
            throw new ToolException("The file is not valid UTF-8 or BOM-marked UTF-16 text. No Markdown was saved.");
        }
    }

    internal static string LiteralMarkdown(string source, CancellationToken ct)
    {
        // A CommonMark fenced block keeps punctuation and markup literal.
        // Choose a fence longer than every matching run in the body. Prefer the shorter safe marker.
        char prior = '\0';
        int run = 0, ticks = 0, tildes = 0;
        for (int i = 0; i < source.Length; i++)
        {
            if ((i & 0xfff) == 0) ct.ThrowIfCancellationRequested();
            char c = source[i];
            if (char.IsControl(c) && c is not ('\r' or '\n' or '\t'))
                throw new ToolException("This TXT file contains binary or unsupported control characters. No Markdown was saved.");
            run = c == prior ? run + 1 : 1;
            if (c == (char)0x60) ticks = Math.Max(ticks, run);
            if (c == '~') tildes = Math.Max(tildes, run);
            prior = c;
        }
        var fence = ticks <= tildes ? new string((char)0x60, Math.Max(3, ticks + 1))
            : new string('~', Math.Max(3, tildes + 1));
        // Normalize only CR and LF; keep Unicode separators as ordinary characters.
        string body = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        ct.ThrowIfCancellationRequested();
        return fence + "\n" + body + (body.Length == 0 || body.EndsWith('\n') ? "" : "\n") + fence + "\n";
    }
}
