using System.Text.RegularExpressions;

namespace CtxDrop.Domain;

/// <summary>Redacts common credential forms before text reaches local logs or user-facing failures.</summary>
public static class SecretRedactor
{
    static readonly Regex Authorization = new(
        @"(?<prefix>\bauthorization\s*[:=]\s*)(?<scheme>bearer|basic)\s+[^\s,;]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Treat escaped characters as part of the quoted value, not its end. An
    // unterminated recognized credential is redacted through the end of the
    // diagnostic rather than falling back to a whitespace-delimited value.
    const string DoubleQuoted = @"""(?:\\[\s\S]|[^""\\])*(?:""|\\?\z)";
    const string SingleQuoted = @"'(?:\\[\s\S]|[^'\\])*(?:'|\\?\z)";

    static readonly Regex JsonAuthorization = new(
        @"(?<prefix>""authorization""\s*:\s*)" + DoubleQuoted,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static readonly Regex Assignment = new(
        @"(?<prefix>""?(?:password|passwd|pwd|token|access[_-]?token|refresh[_-]?token|api[_-]?key|client[_-]?secret|secret|private[_-]?key)""?\s*[:=]\s*)(?<value>" +
        DoubleQuoted + "|" + SingleQuoted + @"|[^\s,;&""'][^\s,;&]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static readonly Regex UrlCredentials = new(
        @"(?<scheme>https?://)[^\s/?#@]+:[^\s/?#@]+@",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    static readonly Regex TokenFormats = new(
        @"\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[A-Z0-9]{16}|sk-(?:proj-)?[A-Za-z0-9_-]{20,}|eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static string Redact(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        value = Authorization.Replace(value, "${prefix}${scheme} [REDACTED]");
        value = JsonAuthorization.Replace(value, match => match.Groups["prefix"].Value + "\"[REDACTED]\"");
        value = Assignment.Replace(value, RedactAssignment);
        value = UrlCredentials.Replace(value, "${scheme}[REDACTED]@");
        return TokenFormats.Replace(value, "[REDACTED]");
    }

    static string RedactAssignment(Match match)
    {
        var raw = match.Groups["value"].Value;
        if (raw[0] is '"' or '\'')
            return match.Groups["prefix"].Value + raw[0] + "[REDACTED]" + raw[0];
        return match.Groups["prefix"].Value + "[REDACTED]";
    }
}
