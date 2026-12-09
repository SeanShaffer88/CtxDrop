using System.IO.Compression;
using System.Xml.Linq;

namespace CtxDrop.Core;

/// <summary>
/// Finds the cover image inside an EPUB with no outside tool: an EPUB is a zip, and its
/// package file (the OPF) names the cover in the manifest. Current books mark the cover
/// item with a "cover-image" property; older books name it through a metadata cover tag
/// or a plain "cover" id, and some only name the file itself "cover" — all four shapes
/// are read, in that order. Pure parsing, so tests can drive it with a synthetic book.
/// </summary>
public static class EpubCover
{
    /// <summary>One cover image inside the book: its zip entry path and its file extension (with dot, lowercase).</summary>
    public sealed record Cover(string EntryPath, string Extension);

    /// <summary>The book's cover, or null when the book names none.</summary>
    public static Cover? FindCover(ZipArchive zip)
    {
        var opfPath = RootFilePath(zip)
            ?? zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".opf", StringComparison.OrdinalIgnoreCase))?.FullName;
        if (opfPath is null) return null;
        var opfEntry = Find(zip, opfPath);
        if (opfEntry is null) return null;

        XDocument opf;
        using (var s = opfEntry.Open()) opf = XDocument.Load(s);

        var items = opf.Descendants().Where(e => e.Name.LocalName == "item")
            .Select(e => new ManifestItem(
                (string?)e.Attribute("id"),
                (string?)e.Attribute("href"),
                (string?)e.Attribute("media-type"),
                (string?)e.Attribute("properties")))
            .Where(i => i.Href is not null)
            .ToList();

        var coverId = opf.Descendants().Where(e => e.Name.LocalName == "meta")
            .Where(e => string.Equals((string?)e.Attribute("name"), "cover", StringComparison.OrdinalIgnoreCase))
            .Select(e => (string?)e.Attribute("content"))
            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id));

        var hit = items.FirstOrDefault(i => IsImage(i) && HasProperty(i, "cover-image"))
            ?? (coverId is null ? null : items.FirstOrDefault(i => IsImage(i) && string.Equals(i.Id, coverId, StringComparison.OrdinalIgnoreCase)))
            ?? items.FirstOrDefault(i => IsImage(i) && string.Equals(i.Id, "cover", StringComparison.OrdinalIgnoreCase))
            ?? items.FirstOrDefault(i => IsImage(i) && FileName(i.Href!).Contains("cover", StringComparison.OrdinalIgnoreCase));
        if (hit is null) return null;

        var dir = opfPath.Contains('/') ? opfPath[..opfPath.LastIndexOf('/')] : "";
        var entry = Find(zip, Resolve(dir, hit.Href!));
        return entry is null ? null
            : new Cover(entry.FullName, Path.GetExtension(entry.FullName).ToLowerInvariant());
    }

    sealed record ManifestItem(string? Id, string? Href, string? MediaType, string? Properties);

    static bool IsImage(ManifestItem i) => i.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    static bool HasProperty(ManifestItem i, string name) =>
        i.Properties?.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase)) == true;

    static string FileName(string href) => href.Split('/')[^1];

    /// <summary>The package file the container names (META-INF/container.xml's rootfile).</summary>
    static string? RootFilePath(ZipArchive zip)
    {
        var container = Find(zip, "META-INF/container.xml");
        if (container is null) return null;
        XDocument doc;
        using (var s = container.Open()) doc = XDocument.Load(s);
        return doc.Descendants().Where(e => e.Name.LocalName == "rootfile")
            .Select(e => (string?)e.Attribute("full-path"))
            .FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
    }

    static ZipArchiveEntry? Find(ZipArchive zip, string path) =>
        zip.Entries.FirstOrDefault(e => string.Equals(e.FullName, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>Joins an OPF-relative href to the package file's folder, decoding %XX escapes and folding "." / ".." steps.</summary>
    static string Resolve(string baseDir, string href)
    {
        href = Uri.UnescapeDataString(href.Split('#')[0]);
        var parts = (baseDir.Length == 0 ? href : baseDir + "/" + href).Split('/');
        var stack = new List<string>();
        foreach (var p in parts)
        {
            if (p == "..") { if (stack.Count > 0) stack.RemoveAt(stack.Count - 1); }
            else if (p != "." && p.Length > 0) stack.Add(p);
        }
        return string.Join("/", stack);
    }
}
