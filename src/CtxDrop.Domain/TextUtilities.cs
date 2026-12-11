using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace CtxDrop.Domain;

/// <summary>Bounded, deterministic text utilities. No file, process, network or clipboard access.</summary>
public static class TextUtilities
{
    /// <summary>Maximum UTF-16 input characters for these in-memory operations.</summary>
    public const int MaxInputChars = 4 * 1024 * 1024;
    /// <summary>Maximum UTF-16 output characters. Expanding transforms fail rather than truncate.</summary>
    public const int MaxOutputChars = 8 * 1024 * 1024;

    static void Guard(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (text.Length > MaxInputChars) throw new ArgumentException("This action accepts at most 4 million text characters.");
    }

    static string Finish(StringBuilder value)
    {
        if (value.Length > MaxOutputChars) throw new ArgumentException("The result is too large for this text action.");
        return value.ToString();
    }

    static void Append(StringBuilder target, string value)
    {
        if ((long)target.Length + value.Length > MaxOutputChars)
            throw new ArgumentException("The result is too large for this text action.");
        target.Append(value);
    }

    static void Append(StringBuilder target, ReadOnlySpan<char> value)
    {
        if ((long)target.Length + value.Length > MaxOutputChars)
            throw new ArgumentException("The result is too large for this text action.");
        target.Append(value);
    }

    static string Newline(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    static string[] Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

    /// <summary>Sorts stably by UTF-16 line length; equal lengths keep input order.</summary>
    public static string SortByLength(string text, bool descending, CancellationToken ct = default)
    {
        Guard(text, ct);
        var lines = Lines(text).ToList();
        bool trailing = text.EndsWith('\n') || text.EndsWith('\r');
        if (trailing) lines.RemoveAt(lines.Count - 1);
        var sorted = descending ? lines.OrderByDescending(s => s.Length) : lines.OrderBy(s => s.Length);
        var result = string.Join(Newline(text), sorted);
        ct.ThrowIfCancellationRequested();
        return trailing ? result + Newline(text) : result;
    }

    // User patterns use the nonbacktracking engine with a short pattern and timeout.
    // Unsupported backreferences/lookarounds are rejected, never retried with backtracking.
    // https://learn.microsoft.com/en-us/dotnet/standard/base-types/best-practices-regex
    static Regex Pattern(string pattern, bool ignoreCase)
    {
        if (pattern.Length is 0 or > 256) throw new ArgumentException("Use a search expression with 1 to 256 characters.");
        return new Regex(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant
            | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), TimeSpan.FromMilliseconds(250));
    }

    /// <summary>Keeps or removes matching lines. Regex supports the .NET nonbacktracking subset only.</summary>
    public static string FilterLines(string text, string find, bool regex, bool keep, bool ignoreCase, CancellationToken ct = default)
    {
        Guard(text, ct);
        if (string.IsNullOrEmpty(find)) throw new ArgumentException("Enter text or an expression to find.");
        var expression = regex ? Pattern(find, ignoreCase) : null;
        var timer = Stopwatch.StartNew();
        var lines = Lines(text);
        bool trailing = text.EndsWith('\n') || text.EndsWith('\r');
        var output = new StringBuilder();
        int count = trailing ? lines.Length - 1 : lines.Length;
        bool first = true;
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (timer.Elapsed > TimeSpan.FromSeconds(5)) throw new ArgumentException("The line search exceeded 5 seconds.");
            bool match = expression?.IsMatch(lines[i]) ?? lines[i].Contains(find,
                ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            if (match != keep) continue;
            if (!first) Append(output, Newline(text));
            Append(output, lines[i]); first = false;
        }
        if (trailing && !first) Append(output, Newline(text));
        return Finish(output);
    }

    /// <summary>Regex replacement with bounded output; standard .NET capture replacement syntax is supported.</summary>
    public static string Replace(string text, string find, string replacement, bool ignoreCase, CancellationToken ct = default)
    {
        Guard(text, ct);
        if (replacement.Length > 4096) throw new ArgumentException("Use at most 4096 replacement characters.");
        var expression = Pattern(find, ignoreCase);
        var output = new StringBuilder();
        var timer = Stopwatch.StartNew();
        int position = 0;
        foreach (Match match in expression.Matches(text))
        {
            ct.ThrowIfCancellationRequested();
            if (timer.Elapsed > TimeSpan.FromSeconds(5)) throw new ArgumentException("The replacement exceeded 5 seconds.");
            Append(output, text.AsSpan(position, match.Index - position));
            AppendReplacement(output, text, replacement, expression, match);
            position = match.Index + match.Length;
        }
        Append(output, text.AsSpan(position));
        return Finish(output);
    }

    // Expand one substitution token at a time, so $`/$'/$_ and large captures cannot
    // allocate a huge temporary string before the result budget is checked.
    static void AppendReplacement(StringBuilder output, string input, string replacement, Regex expression, Match match)
    {
        var names = expression.GetGroupNames().ToHashSet(StringComparer.Ordinal);
        names.UnionWith(expression.GetGroupNumbers().Select(n => n.ToString(CultureInfo.InvariantCulture)));
        for (int i = 0; i < replacement.Length; i++)
        {
            if (replacement[i] != '$' || i + 1 == replacement.Length) { Append(output, replacement.AsSpan(i, 1)); continue; }
            char token = replacement[i + 1];
            switch (token)
            {
                case '$': Append(output, "$"); i++; continue;
                case '&': Append(output, match.ValueSpan); i++; continue;
                case '`': Append(output, input.AsSpan(0, match.Index)); i++; continue;
                case '\'': Append(output, input.AsSpan(match.Index + match.Length)); i++; continue;
                case '_': Append(output, input); i++; continue;
                case '+':
                    var last = expression.GetGroupNumbers().Reverse().Select(n => match.Groups[n]).FirstOrDefault(g => g.Success);
                    if (last is not null) Append(output, last.ValueSpan);
                    i++; continue;
            }
            int end = i + 1;
            string? name = null;
            if (token == '{')
            {
                end = replacement.IndexOf('}', i + 2);
                if (end >= 0) name = replacement[(i + 2)..end];
            }
            else if (token is >= '0' and <= '9')
            {
                while (end + 1 < replacement.Length && replacement[end + 1] is >= '0' and <= '9') end++;
                name = replacement[(i + 1)..(end + 1)];
                if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) name = number.ToString(CultureInfo.InvariantCulture);
            }
            if (name is not null && int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int groupNumber)
                && expression.GetGroupNumbers().Contains(groupNumber)) { Append(output, match.Groups[groupNumber].ValueSpan); i = end; }
            else if (name is not null && names.Contains(name)) { Append(output, match.Groups[name].ValueSpan); i = end; }
            else Append(output, "$");
        }
    }

    /// <summary>Normalizes horizontal white space while preserving paragraph and line breaks.</summary>
    public static string NormalizeSpace(string text, CancellationToken ct = default) =>
        MapLines(text, s => Regex.Replace(s, @"[^\S\r\n]+", " ", RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(250)).Trim(), ct);

    /// <summary>Adds literal prefix and suffix to each line; the final terminator is not an extra line.</summary>
    public static string Affix(string text, string prefix, string suffix, CancellationToken ct = default)
    {
        if (prefix.Length + suffix.Length > 4096) throw new ArgumentException("Use at most 4096 prefix and suffix characters.");
        return MapLines(text, line => prefix + line + suffix, ct);
    }

    static string MapLines(string text, Func<string, string> transform, CancellationToken ct)
    {
        Guard(text, ct);
        if (text.Length == 0) return "";
        var lines = Lines(text);
        bool trailing = text.EndsWith('\n') || text.EndsWith('\r');
        int count = trailing ? lines.Length - 1 : lines.Length;
        var output = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i > 0) Append(output, Newline(text));
            Append(output, transform(lines[i]));
        }
        if (trailing) Append(output, Newline(text));
        return Finish(output);
    }

    /// <summary>Unwraps paragraphs at blank lines. Wrap uses Unicode text elements and does not split a word.</summary>
    public static string Wrap(string text, int width, bool unwrap, CancellationToken ct = default)
    {
        Guard(text, ct);
        if (width is < 10 or > 1000) throw new ArgumentOutOfRangeException(nameof(width), "Use a width from 10 to 1000.");
        var output = new StringBuilder();
        var words = new List<string>();
        string nl = Newline(text);
        void Flush()
        {
            int column = 0;
            foreach (var word in words)
            {
                ct.ThrowIfCancellationRequested();
                int length = StringInfo.ParseCombiningCharacters(word).Length;
                if (!unwrap && column > 0 && column + 1 + length > width) { Append(output, nl); column = 0; }
                if (column > 0) { Append(output, " "); column++; }
                Append(output, word); column += length;
            }
            words.Clear();
        }
        var lines = Lines(text);
        for (int i = 0; i < lines.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                Flush();
                if (i != lines.Length - 1) { Append(output, nl); if (i > 0 && lines[i - 1].Length > 0) Append(output, nl); }
            }
            else words.AddRange(lines[i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
        Flush();
        if ((text.EndsWith('\n') || text.EndsWith('\r')) && (output.Length == 0 || output[^1] != '\n')) Append(output, nl);
        return Finish(output);
    }

    /// <summary>Plain text from common Markdown syntax; keeps fenced code content and link labels.</summary>
    public static string StripMarkdown(string text, CancellationToken ct = default)
    {
        Guard(text, ct);
        bool fenced = false;
        char fence = '\0';
        int fenceLength = 0;
        return MapLines(text, line =>
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                char marker = trimmed[0];
                int length = trimmed.TakeWhile(c => c == marker).Count();
                if (!fenced) { fenced = true; fence = marker; fenceLength = length; return ""; }
                if (marker == fence && length >= fenceLength && trimmed[length..].Trim().Length == 0) { fenced = false; return ""; }
            }
            if (fenced) return line;
            string R(string value, string pattern, string replace) => Regex.Replace(value, pattern, replace,
                RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(250));
            var value = R(line, @"^\s{0,3}(?:#{1,6}\s+|>\s?|[-+*]\s+|\d+[.)]\s+)", "");
            value = R(value, @"!?\[([^\]\r\n]*)\]\([^\)\r\n]*\)", "$1");
            value = R(value, @"`([^`\r\n]+)`", "$1");
            value = R(value, @"\*{1,2}([^*\r\n]+)\*{1,2}", "$1");
            return R(value, @"~~([^~\r\n]+)~~", "$1");
        }, ct);
    }

    /// <summary>Reading estimate at 200 words/minute and up to ten frequent Unicode words, ordered deterministically.</summary>
    public static string ReadingReport(string text, CancellationToken ct = default)
    {
        Guard(text, ct);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        int total = 0;
        foreach (Match match in Regex.Matches(text, @"[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*", RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1)))
        {
            ct.ThrowIfCancellationRequested();
            string word = match.Value.ToLowerInvariant();
            counts[word] = counts.GetValueOrDefault(word) + 1; total++;
        }
        var top = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(10);
        return string.Format(CultureInfo.InvariantCulture, "Reading time: {0} min at 200 words/minute.\nTop words: {1}",
            (int)Math.Ceiling(total / 200.0), string.Join(", ", top.Select(kv => $"{kv.Key} ({kv.Value.ToString(CultureInfo.InvariantCulture)})")));
    }

    /// <summary>Formats XML without resolving DTDs or external entities. Text nodes and xml:space content are preserved.</summary>
    public static string FormatXml(string text, bool minify, CancellationToken ct = default)
    {
        Guard(text, ct);
        // https://learn.microsoft.com/en-us/dotnet/api/system.xml.xmlreadersettings.dtdprocessing
        using var input = new StringReader(text.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxInputChars,
            IgnoreWhitespace = false,
        });
        while (reader.Read())
        {
            ct.ThrowIfCancellationRequested();
            if (reader.Depth > 128) throw new XmlException("XML nesting exceeds 128 levels.");
        }
        using var checkedInput = new StringReader(text.TrimStart('\uFEFF'));
        using var checkedReader = XmlReader.Create(checkedInput, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxInputChars,
            IgnoreWhitespace = false,
        });
        var document = XDocument.Load(checkedReader, LoadOptions.PreserveWhitespace);
        ct.ThrowIfCancellationRequested();
        // Remove indentation only in element-only content; mixed content and xml:space retain their exact text.
        foreach (var element in document.Descendants())
        {
            ct.ThrowIfCancellationRequested();
            bool preserve = element.AncestorsAndSelf().Select(e => (string?)e.Attribute(XNamespace.Xml + "space"))
                .FirstOrDefault(s => s is not null) == "preserve";
            if (!preserve && element.Elements().Any() && !element.Nodes().OfType<XText>().Any(t => !string.IsNullOrWhiteSpace(t.Value)))
                foreach (var node in element.Nodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).ToList()) node.Remove();
        }
        using var output = new BoundedWriter(ct);
        using (var writer = XmlWriter.Create(output, new XmlWriterSettings
        {
            Indent = !minify, OmitXmlDeclaration = true, NewLineChars = "\n", NewLineHandling = NewLineHandling.None,
        })) document.Save(writer);
        return output.ToString();
    }

    sealed class BoundedWriter(CancellationToken cancellation) : TextWriter
    {
        readonly StringBuilder _text = new();
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char value) { cancellation.ThrowIfCancellationRequested(); Append(_text, new ReadOnlySpan<char>(in value)); }
        public override void Write(string? value) { cancellation.ThrowIfCancellationRequested(); if (value is not null) Append(_text, value); }
        public override void Write(char[] buffer, int index, int count) => Write(buffer.AsSpan(index, count));
        public override void Write(ReadOnlySpan<char> value) { cancellation.ThrowIfCancellationRequested(); Append(_text, value); }
        public override string ToString() => _text.ToString();
    }

    /// <summary>Escapes table cells as literal Markdown. First row is the header; ragged rows are padded.</summary>
    public static string MarkdownTable(IReadOnlyList<IReadOnlyList<string>> rows, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (rows.Count == 0) throw new ArgumentException("The table has no rows.");
        int columns = rows.Max(r => r.Count);
        if (columns is 0 or > 1000 || rows.Count > 100000) throw new ArgumentException("The table exceeds 1000 columns or 100000 rows.");
        var output = new StringBuilder();
        void Row(IReadOnlyList<string> cells)
        {
            Append(output, "|");
            for (int c = 0; c < columns; c++)
            {
                ct.ThrowIfCancellationRequested();
                var cell = c < cells.Count ? cells[c] : "";
                Guard(cell, ct);
                cell = cell.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                    .Replace("\\", "\\\\").Replace("|", "\\|").Replace("`", "\\`").Replace("*", "\\*").Replace("_", "\\_")
                    .Replace("[", "\\[").Replace("]", "\\]").Replace("\r\n", "<br>").Replace("\n", "<br>").Replace("\r", "<br>");
                Append(output, " " + cell + " |");
            }
            Append(output, "\n");
        }
        Row(rows[0]); Row(Enumerable.Repeat("---", columns).ToArray());
        foreach (var row in rows.Skip(1)) Row(row);
        return Finish(output);
    }
}
