using System.Text;
using System.Text.RegularExpressions;

namespace CtxDrop.Domain;

/// <summary>Rule-based privacy redaction and Markdown document navigation. No I/O or remote services.</summary>
public static class TextDocuments
{
    static Regex R(string pattern) => new(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking | RegexOptions.Multiline, TimeSpan.FromMilliseconds(500));
    static void Guard(string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (text.Length > TextUtilities.MaxInputChars) throw new ArgumentException("This action accepts at most 4 million text characters.");
    }

    /// <summary>Hides email, telephone and Luhn-valid card patterns. This is a rule-based aid, not a guarantee of anonymization.</summary>
    public static string Redact(string text, bool emails, bool phones, bool cards, CancellationToken ct = default)
    {
        Guard(text, ct);
        if (cards)
        {
            var output = new StringBuilder();
            var expression = R(@"\b(?:[0-9][ -]?){12,18}[0-9]\b");
            int search = 0, position = 0;
            while (search < text.Length)
            {
                ct.ThrowIfCancellationRequested();
                var match = expression.Match(text, search);
                if (!match.Success) break;
                var digits = match.Value.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
                int sum = 0; bool twice = false;
                for (int i = digits.Length - 1; i >= 0; i--) { int d = digits[i]; if (twice) { d *= 2; if (d > 9) d -= 9; } sum += d; twice = !twice; }
                if (digits.Distinct().Count() > 1 && sum % 10 == 0)
                {
                    output.Append(text.AsSpan(position, match.Index - position)).Append("[card]");
                    position = match.Index + match.Length; search = position;
                }
                else search = match.Index + 1; // A failed candidate must not hide a valid overlapping card.
            }
            output.Append(text.AsSpan(position)); text = output.ToString();
        }
        if (phones) text = R(@"\+?\d[\d ().-]{5,30}\d").Replace(text, m =>
        {
            ct.ThrowIfCancellationRequested();
            int digits = m.Value.Count(char.IsAsciiDigit);
            return digits is >= 7 and <= 15 ? "[phone]" : m.Value;
        });
        if (emails) text = R(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}").Replace(text, "[email]");
        ct.ThrowIfCancellationRequested();
        if (text.Length > TextUtilities.MaxOutputChars) throw new ArgumentException("The redacted result is too large.");
        return text;
    }

    /// <summary>ATX and Setext headings outside fenced code, with deterministic GitHub-style Unicode anchors.</summary>
    public static string TableOfContents(string text, CancellationToken ct = default)
    {
        Guard(text, ct);
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var output = new StringBuilder();
        bool fenced = false; char fence = '\0'; int fenceLength = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var line = lines[i].TrimStart();
            if (line.StartsWith("```") || line.StartsWith("~~~"))
            {
                int length = line.TakeWhile(c => c == line[0]).Count();
                if (!fenced) { fenced = true; fence = line[0]; fenceLength = length; }
                else if (line[0] == fence && length >= fenceLength && line[length..].Trim().Length == 0) fenced = false;
                continue;
            }
            if (fenced) continue;
            int level = line.TakeWhile(c => c == '#').Count();
            string? title = level is >= 1 and <= 6 && line.Length > level && char.IsWhiteSpace(line[level])
                ? R(@"[ \t]+#+[ \t]*$").Replace(line[level..], "").Trim() : null;
            if (title is null && i + 1 < lines.Length && line.Length > 0)
            {
                var next = lines[i + 1].Trim();
                if (next.Length > 0 && (next.All(c => c == '=') || next.All(c => c == '-'))) { title = line; level = next[0] == '=' ? 1 : 2; i++; }
            }
            if (title is null) continue;
            title = TextUtilities.StripMarkdown(title, ct);
            string anchor = string.Concat(title.ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is '_' or '-' || char.IsWhiteSpace(c)))
                .Replace(' ', '-').Replace('\t', '-');
            string destination = anchor;
            for (int suffix = 1; !anchors.Add(destination); suffix++)
                destination = anchor + "-" + suffix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            output.Append(' ', (level - 1) * 2).Append("- [").Append(title.Replace("[", "\\[").Replace("]", "\\]"))
                .Append("](#").Append(destination).Append(")\n");
            if (output.Length > TextUtilities.MaxOutputChars) throw new ArgumentException("The table of contents is too large.");
        }
        return output.ToString();
    }

    /// <summary>Unique inline, reference-definition, angle and bare web links. Relative Markdown destinations are retained.</summary>
    public static string Links(string text, CancellationToken ct = default)
    {
        Guard(text, ct);
        var output = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pattern = R(@"\]\(\s*(?:<(?<mdangle>[^>\r\n]+)>|(?<md>[^\s)]+))(?:\s+[^)\r\n]*)?\)|^\s{0,3}\[[^\]\r\n]+\]:\s*(?<reference>\S+)|<(?<angle>https?://[^>\s]+)>|(?<url>https?://[^\s<>]+)");
        foreach (Match match in pattern.Matches(text))
        {
            ct.ThrowIfCancellationRequested();
            string value = new[] { "mdangle", "md", "reference", "angle", "url" }.Select(n => match.Groups[n]).First(g => g.Success).Value.TrimEnd('.', ',', ';');
            if (seen.Add(value)) output.Add(value);
        }
        var result = string.Join('\n', output);
        if (result.Length > TextUtilities.MaxOutputChars) throw new ArgumentException("The link list is too large.");
        return result.Length > 0 ? result + "\n" : "";
    }
}
