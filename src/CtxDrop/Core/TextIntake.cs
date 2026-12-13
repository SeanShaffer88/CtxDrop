using System.Globalization;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Operations on an explicitly supplied piece of text. Nothing is opened or fetched.</summary>
internal static class TextIntake
{
    internal const int MaxCharacters = 1024 * 1024;

    internal readonly record struct Link(string Markdown, string? Clean);

    internal static Link? DescribeLink(string text)
    {
        var url = text.Trim();
        if (!IsWebLink(url, out var uri)) return null;

        // Angle delimiters keep parentheses in the address from ending the Markdown link.
        // Escape entity starts to keep query text literal when the link is rendered.
        string host = uri!.Host.Replace("[", "\\[", StringComparison.Ordinal).Replace("]", "\\]", StringComparison.Ordinal);
        string destination = url.Replace("&", "&amp;", StringComparison.Ordinal);
        return new Link($"[{host}](<{destination}>)", CleanTrackingOnlyQuery(url));
    }

    internal static bool IsWebLink(string url, out Uri? uri)
    {
        uri = null;
        return url.Length is > 0 and <= 32 * 1024
            && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            && !url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)
                || char.GetUnicodeCategory(c) == UnicodeCategory.Format || c is '<' or '>' or '\\' or '"')
            && Uri.TryCreate(url, UriKind.Absolute, out uri)
            && uri.Host.Length > 0 && uri.UserInfo.Length == 0;
    }

    // Only a plain query made entirely of recognized campaign fields can be removed.
    // Preserve mixed, ambiguous, fragment-bearing, and signed-looking addresses unchanged.
    // Do not serialize through Uri: normalizing the address could alter unrelated bytes.
    static string? CleanTrackingOnlyQuery(string url)
    {
        int query = url.IndexOf('?');
        if (query < 0 || url.Contains('#')) return null;

        foreach (var pair in url[(query + 1)..].Split('&'))
        {
            int equals = pair.IndexOf('=');
            if (equals < 1 || pair.Contains(';') || pair.Contains('?')) return null;
            switch (pair[..equals].ToLowerInvariant())
            {
                case "utm_source":
                case "utm_medium":
                case "utm_campaign":
                case "utm_term":
                case "utm_content":
                case "utm_id":
                    break;
                default:
                    return null;
            }
        }

        return url[..query];
    }

    // Only used after Save text for file actions and an explicit destination selection.
    // Stage beside the requested destination and never replace a file that already exists.
    internal static void SaveNew(string destination, string text)
    {
        destination = Path.GetFullPath(destination);
        string directory = Path.GetDirectoryName(destination) ?? throw new IOException("A destination folder is required.");
        string temp = Path.Combine(directory, $".ctxdrop-text-{Guid.NewGuid():N}.partial");
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                using var writer = new StreamWriter(stream, new UTF8Encoding(false, true));
                writer.Write(text);
            }
            File.Move(temp, destination, overwrite: false);
            ownsTemp = false;
        }
        finally
        {
            if (ownsTemp)
            {
                try { File.Delete(temp); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
