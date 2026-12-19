namespace CtxDrop.Core;

/// <summary>Advisory only: inspect the names of explicitly selected files, never their bytes.</summary>
internal static class SensitiveSelectionNotice
{
    const int MaximumPaths = 5000;
    const int MaximumPathLength = 32768;
    const int MaximumNameLength = 255;
    static readonly HashSet<string> KeyExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".pem", ".key", ".pfx", ".p12", ".jks", ".keystore", ".kdb", ".kdbx" };
    static readonly HashSet<string> PrivateNames = new(StringComparer.OrdinalIgnoreCase)
        { ".env", ".netrc", "_netrc", ".npmrc", ".pypirc", ".git-credentials",
          "id_rsa", "id_dsa", "id_ecdsa", "id_ed25519", "id_ecdsa_sk", "id_ed25519_sk" };
    static readonly HashSet<string> SampleNames = new(StringComparer.OrdinalIgnoreCase)
        { "example", "sample", "template", "dist" };
    static readonly HashSet<string> SecretStems = new(StringComparer.OrdinalIgnoreCase)
        { "password", "passwords", "credentials", "secrets", "appsettings" };
    static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".txt", ".csv", ".json", ".yaml", ".yml", ".xml", ".ini", ".toml", ".conf", ".config" };

    internal static bool Applies(IEnumerable<InputItem> items, IReadOnlyList<string>? originalPaths = null)
    {
        HashSet<string>? explicitPaths = null;
        foreach (var item in items.Take(MaximumPaths))
        {
            if (item.Path.Length > MaximumPathLength || !IsSensitiveName(item.Name)) continue;
            if (item.Root is null) return true;
            if (originalPaths is null) continue;
            // A file selected both in a folder and explicitly can be deduplicated
            // as a folder member by ingestion. Compare only the original path text.
            explicitPaths ??= NormalizeOriginalPaths(originalPaths);
            if (explicitPaths.Contains(item.Path)) return true;
        }
        return false;
    }

    static HashSet<string> NormalizeOriginalPaths(IEnumerable<string> paths)
    {
        var pathsByName = new HashSet<string>(PathIdentity.Comparer);
        foreach (var raw in paths.Take(MaximumPaths))
        {
            if (raw.Length > MaximumPathLength) continue;
            try { pathsByName.Add(Path.GetFullPath(raw.Trim().Trim('"'))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return pathsByName;
    }

    static bool IsSensitiveName(string name)
    {
        if (name.Length == 0 || name.Length > MaximumNameLength) return false;
        if (PrivateNames.Contains(name)) return true;
        if (name.StartsWith(".env.", StringComparison.OrdinalIgnoreCase))
        {
            // .env.local is a live config; .env.local.example is typically a template.
            var tags = name[5..].Split('.');
            return tags.Length > 0 && tags[0].Length > 0 && !SampleNames.Contains(tags[^1]);
        }
        string ext = Path.GetExtension(name);
        return KeyExtensions.Contains(ext) || TextExtensions.Contains(ext)
            && SecretStems.Contains(Path.GetFileNameWithoutExtension(name));
    }

    internal static string Heading => Loc.T("privacy.selectionHeading", "Selected files may contain secrets");
    internal static string Message => Loc.T("privacy.selectionNotice",
        "Selected files may contain keys, passwords, or other secrets. Review before sharing.");
}
