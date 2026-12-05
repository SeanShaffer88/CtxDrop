using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CtxDrop.Core;

/// <summary>Pure text transforms behind the Text actions (no I/O, so they test headlessly).</summary>
public static partial class TextTools
{
    public static readonly string[] LineOps = ["sort", "sortdesc", "dedupe", "reverse", "shuffle", "trim", "noblank", "number"];
    public static readonly string[] CaseOps = ["upper", "lower", "title", "sentence", "camel", "pascal", "snake", "kebab"];
    public static readonly string[] ExtractOps = ["emails", "urls", "ips", "numbers"];
    public static readonly string[] CodecOps = ["base64", "base64-decode", "hex", "hex-decode", "url", "url-decode"];

    /// <summary>The newline a text mostly uses ("\r\n" if it has any, else "\n").</summary>
    public static string NewlineOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    static (List<string> Lines, string Newline, bool TrailingNewline) SplitLines(string text)
    {
        var nl = NewlineOf(text);
        bool trailing = text.EndsWith('\n');
        var body = trailing ? text[..^(text.EndsWith("\r\n", StringComparison.Ordinal) ? 2 : 1)] : text;
        var lines = body.Length == 0 ? [] : body.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        return (lines, nl, trailing);
    }

    static string Join(IEnumerable<string> lines, string nl, bool trailing)
    {
        var s = string.Join(nl, lines);
        return trailing && s.Length > 0 ? s + nl : s;
    }

    public static string Lines(string text, string op, Random? rng = null)
    {
        var (lines, nl, trailing) = SplitLines(text);
        var natural = CultureInfo.CurrentCulture.CompareInfo.GetStringComparer(CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);
        IEnumerable<string> result = op switch
        {
            "sort" => lines.Order(natural),
            "sortdesc" => lines.OrderDescending(natural),
            "dedupe" => lines.Distinct(StringComparer.Ordinal),
            "reverse" => Enumerable.Reverse(lines),
            "shuffle" => Shuffled(lines, rng ?? Random.Shared),
            "trim" => lines.Select(l => l.Trim()),
            "noblank" => lines.Where(l => !string.IsNullOrWhiteSpace(l)),
            "number" => Numbered(lines),
            _ => throw new ArgumentException($"Unknown line operation '{op}'."),
        };
        return Join(result.ToList(), nl, trailing);
    }

    static List<string> Shuffled(List<string> lines, Random rng)
    {
        var copy = lines.ToList();
        rng.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(copy));
        return copy;
    }

    static IEnumerable<string> Numbered(List<string> lines)
    {
        int width = lines.Count.ToString(CultureInfo.InvariantCulture).Length;
        return lines.Select((l, i) => (i + 1).ToString(CultureInfo.InvariantCulture).PadLeft(width) + ". " + l);
    }

    public static string Case(string text, string op)
    {
        var ti = CultureInfo.CurrentCulture.TextInfo;
        return op switch
        {
            "upper" => text.ToUpper(CultureInfo.CurrentCulture),
            "lower" => text.ToLower(CultureInfo.CurrentCulture),
            "title" => ti.ToTitleCase(text.ToLower(CultureInfo.CurrentCulture)),
            "sentence" => Sentence(text.ToLower(CultureInfo.CurrentCulture)),
            "camel" or "pascal" or "snake" or "kebab" => PerLine(text, line => Identifier(line, op)),
            _ => throw new ArgumentException($"Unknown case '{op}'."),
        };
    }

    static string PerLine(string text, Func<string, string> f)
    {
        var (lines, nl, trailing) = SplitLines(text);
        return Join(lines.Select(f), nl, trailing);
    }

    static string Sentence(string lower)
    {
        var chars = lower.ToCharArray();
        bool start = true;
        for (int i = 0; i < chars.Length; i++)
        {
            char ch = chars[i];
            if (start && char.IsLetter(ch)) { chars[i] = char.ToUpper(ch, CultureInfo.CurrentCulture); start = false; }
            else if (ch is '.' or '!' or '?' or '\n') start = true;
            else if (!char.IsWhiteSpace(ch) && ch is not ('"' or '\'' or '(' or '¿' or '¡')) start = false;
        }
        return new string(chars);
    }

    /// <summary>Words split on non-alphanumerics and lower→upper boundaries ("fooBar baz" → foo, Bar, baz).</summary>
    public static List<string> Words(string s) => WordRegex().Matches(s).Select(m => m.Value).ToList();

    static string Identifier(string line, string op)
    {
        var words = Words(line);
        if (words.Count == 0) return line;
        var inv = CultureInfo.InvariantCulture;
        string Cap(string w) => char.ToUpper(w[0], inv) + w[1..].ToLower(inv);
        return op switch
        {
            "camel" => words[0].ToLower(inv) + string.Concat(words.Skip(1).Select(Cap)),
            "pascal" => string.Concat(words.Select(Cap)),
            "snake" => string.Join('_', words.Select(w => w.ToLower(inv))),
            _ => string.Join('-', words.Select(w => w.ToLower(inv))),
        };
    }

    /// <summary>Unique matches in order of first appearance.</summary>
    public static List<string> Extract(string text, string what)
    {
        IEnumerable<string> found = what switch
        {
            "emails" => EmailRegex().Matches(text).Select(m => m.Value.TrimEnd('.')),
            "urls" => UrlRegex().Matches(text).Select(m => m.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"')),
            "ips" => Ipv4Regex().Matches(text).Select(m => m.Value)
                .Concat(Ipv6Regex().Matches(text).Select(m => m.Value).Where(v => v.Count(c => c == ':') >= 2 && IPAddress.TryParse(v, out var a) && a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)),
            "numbers" => NumberRegex().Matches(text).Select(m => m.Value),
            _ => throw new ArgumentException($"Unknown extraction '{what}'."),
        };
        return found.Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Plain text from HTML: drops scripts/styles/tags, keeps block breaks, decodes entities.</summary>
    public static string StripHtml(string html)
    {
        var s = ScriptRegex().Replace(html, "");
        s = BreakRegex().Replace(s, "\n");
        s = TagRegex().Replace(s, "");
        s = WebUtility.HtmlDecode(s);
        var lines = s.Replace("\r\n", "\n").Split('\n').Select(l => SpaceRegex().Replace(l, " ").Trim());
        var sb = new StringBuilder();
        int blanks = 0;
        foreach (var l in lines)
        {
            if (l.Length == 0) { if (sb.Length > 0 && ++blanks == 1) sb.Append('\n'); continue; }
            blanks = 0;
            sb.Append(l).Append('\n');
        }
        return sb.ToString().TrimEnd('\n') + "\n";
    }

    public sealed record Stats(int Lines, int Words, int Chars, int CharsNoSpaces);

    public static Stats Count(string text)
    {
        int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith('\n') ? 0 : 1);
        int words = WhitespaceSplit().Split(text.Trim()).Count(w => w.Length > 0);
        var info = new StringInfo(text);
        int chars = info.LengthInTextElements;
        int noSpace = new StringInfo(new string(text.Where(c => !char.IsWhiteSpace(c)).ToArray())).LengthInTextElements;
        return new Stats(lines, words, chars, noSpace);
    }

    /// <summary>Encodes raw bytes or decodes text. Returns bytes to write.</summary>
    public static byte[] Codec(byte[] input, string op)
    {
        string AsText() => TextOps.Decode(input).Text.Trim();
        return op switch
        {
            "base64" => Encoding.ASCII.GetBytes(Convert.ToBase64String(input, Base64FormattingOptions.InsertLineBreaks)),
            "base64-decode" => Convert.FromBase64String(WhitespaceRegex().Replace(AsText(), "")),
            "hex" => Encoding.ASCII.GetBytes(Convert.ToHexString(input).ToLowerInvariant()),
            "hex-decode" => Convert.FromHexString(HexNoise().Replace(AsText(), "")),
            "url" => Encoding.UTF8.GetBytes(Uri.EscapeDataString(TextOps.Decode(input).Text)),
            "url-decode" => Encoding.UTF8.GetBytes(Uri.UnescapeDataString(AsText().Replace('+', ' '))),
            _ => throw new ArgumentException($"Unknown codec '{op}'."),
        };
    }

    /// <summary>True when bytes are strict UTF-8 without control characters other than whitespace.</summary>
    public static bool LooksLikeText(byte[] bytes)
    {
        try
        {
            var s = new UTF8Encoding(false, true).GetString(bytes);
            return !s.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'));
        }
        catch (DecoderFallbackException) { return false; }
    }

    const int T = 2000; // regex timeout, ms
    [GeneratedRegex(@"\p{Lu}?\p{Ll}+\d*|\p{Lu}+(?!\p{Ll})\d*|\d+|\p{Lo}+", RegexOptions.None, T)] private static partial Regex WordRegex();
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}", RegexOptions.None, T)] private static partial Regex EmailRegex();
    [GeneratedRegex(@"\b(?:https?|ftp)://[^\s<>""'()\[\]{}]+", RegexOptions.IgnoreCase, T)] private static partial Regex UrlRegex();
    [GeneratedRegex(@"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![\d.]\d)", RegexOptions.None, T)] private static partial Regex Ipv4Regex();
    [GeneratedRegex(@"(?<![0-9A-Fa-f:])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?![0-9A-Fa-f:])", RegexOptions.None, T)] private static partial Regex Ipv6Regex();
    [GeneratedRegex(@"(?<![\w.])-?\d+(?:\.\d+)?(?![\w])", RegexOptions.None, T)] private static partial Regex NumberRegex();
    [GeneratedRegex(@"<(script|style|noscript|template)\b[^>]*>.*?</\1\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline, T)] private static partial Regex ScriptRegex();
    [GeneratedRegex(@"<br\s*/?>|</(p|div|li|tr|h[1-6]|blockquote|pre|section|article|header|footer|table)\s*>", RegexOptions.IgnoreCase, T)] private static partial Regex BreakRegex();
    [GeneratedRegex(@"<[^>]+>", RegexOptions.None, T)] private static partial Regex TagRegex();
    [GeneratedRegex(@"[ \t\u00A0]+", RegexOptions.None, T)] private static partial Regex SpaceRegex();
    [GeneratedRegex(@"\s+", RegexOptions.None, T)] private static partial Regex WhitespaceSplit();
    [GeneratedRegex(@"\s+", RegexOptions.None, T)] private static partial Regex WhitespaceRegex();
    [GeneratedRegex(@"[\s:\-]|0x", RegexOptions.IgnoreCase, T)] private static partial Regex HexNoise();
}

/// <summary>CRC-32 (IEEE 802.3, as in zip/PNG), incremental.</summary>
public sealed class Crc32
{
    static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    uint _crc = 0xFFFFFFFFu;

    public void Append(ReadOnlySpan<byte> data)
    {
        uint c = _crc;
        foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        _crc = c;
    }

    public uint Value => _crc ^ 0xFFFFFFFFu;
}
