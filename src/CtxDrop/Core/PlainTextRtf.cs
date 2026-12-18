using System.Text;

namespace CtxDrop.Core;

/// <summary>Writes editable RTF text without invoking an Office process.</summary>
internal static class PlainTextRtf
{
    internal static string Render(string source, CancellationToken ct)
    {
        var result = new StringBuilder(source.Length + 64);
        result.Append(@"{\rtf1\ansi\ansicpg1252\uc1\deff0{\fonttbl{\f0\fnil Calibri;}}\f0 ");
        for (int i = 0; i < source.Length; i++)
        {
            if ((i & 0xfff) == 0) ct.ThrowIfCancellationRequested();
            char c = source[i];
            switch (c)
            {
                case '\r':
                    if (i + 1 < source.Length && source[i + 1] == '\n') i++;
                    result.Append(@"\par ");
                    break;
                case '\n':
                    result.Append(@"\par ");
                    break;
                case '\t':
                    result.Append(@"\tab ");
                    break;
                case '\\':
                case '{':
                case '}':
                    result.Append('\\').Append(c);
                    break;
                default:
                    if (c is >= ' ' and <= '~') result.Append(c);
                    // RTF Unicode escapes encode signed UTF-16 units. The fallback is one ASCII character.
                    else result.Append(@"\u").Append(unchecked((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
                    break;
            }
        }
        ct.ThrowIfCancellationRequested();
        // Finish the last paragraph explicitly so RichEdit keeps intentional trailing blank lines.
        return result.Append(@"\par }").ToString();
    }
}
