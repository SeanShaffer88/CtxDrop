namespace CtxDrop.Core;

/// <summary>
/// Comic book archives (.cbz). A .cbz is a zip of page images, and readers show the
/// pages in name order, so page order here is a natural sort of the entry names
/// (page 10 follows page 9). The rules in this file are pure: no tool, no disk.
/// </summary>
public static class ComicArchive
{
    /// <summary>Formats a comic page can be, by extension: the formats the Detector calls images, minus icons.</summary>
    static readonly HashSet<string> PageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".apng", ".jpg", ".jpeg", ".jfif", ".jpe", ".gif", ".bmp", ".dib",
        ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif",
    };

    /// <summary>
    /// True when a zip entry is a page image. macOS resource forks (a __MACOSX folder,
    /// or a name that starts with ._) are never pages, even when the name ends in an
    /// image extension.
    /// </summary>
    public static bool IsPage(string entryName)
    {
        if (entryName.EndsWith('/') || entryName.EndsWith('\\')) return false;
        if (entryName.Replace('\\', '/').StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) return false;
        var name = FileName(entryName);
        if (name.Length == 0 || name.StartsWith("._", StringComparison.Ordinal)) return false;
        return PageExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>The bare file name of a zip entry (entries use '/', some writers use '\').</summary>
    public static string FileName(string entryName) => entryName.Replace('\\', '/').Split('/')[^1];

    /// <summary>
    /// Splits a comic's entry names into its pages, in reading order, and the count of
    /// the file entries that are not pages (notes, ComicInfo.xml, stray files). Folder
    /// entries are structure, not files: they are neither pages nor counted.
    /// </summary>
    public static (List<string> Pages, int Skipped) Plan(IEnumerable<string> entryNames)
    {
        var pages = new List<string>();
        int skipped = 0;
        foreach (var name in entryNames)
        {
            if (name.EndsWith('/') || name.EndsWith('\\')) continue;
            if (IsPage(name)) pages.Add(name); else skipped++;
        }
        pages.Sort(CompareNatural);
        return (pages, skipped);
    }

    /// <summary>
    /// Natural name order: runs of digits compare by value, the rest case-insensitively,
    /// so "page9" sorts before "page10". A final ordinal pass keeps the order total:
    /// names that differ only by case or by zero padding sort the same way on every run.
    /// </summary>
    public static int CompareNatural(string? a, string? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;
        int ia = 0, ib = 0;
        while (ia < a.Length && ib < b.Length)
        {
            if (char.IsDigit(a[ia]) && char.IsDigit(b[ib]))
            {
                int sa = ia, sb = ib;
                while (ia < a.Length && char.IsDigit(a[ia])) ia++;
                while (ib < b.Length && char.IsDigit(b[ib])) ib++;
                var na = a.AsSpan(sa, ia - sa).TrimStart('0');
                var nb = b.AsSpan(sb, ib - sb).TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                int byDigits = na.CompareTo(nb, StringComparison.Ordinal);
                if (byDigits != 0) return byDigits;
                // Same value, different padding: keep walking; the ordinal pass decides.
            }
            else
            {
                int byChar = char.ToUpperInvariant(a[ia]).CompareTo(char.ToUpperInvariant(b[ib]));
                if (byChar != 0) return byChar;
                ia++; ib++;
            }
        }
        if (ia < a.Length) return 1;
        if (ib < b.Length) return -1;
        return string.CompareOrdinal(a, b);
    }
}
