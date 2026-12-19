using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>The exact transferable display preferences. No whole-profile serializer is used.</summary>
internal sealed record AppearancePreferences(string Theme, string TileTheme, string Accent, int GlassOpacity, string Language);

internal static class AppearanceTransfer
{
    internal const string Schema = "ctxdrop.appearance/1";
    internal const int MaxTransferBytes = 4 * 1024;
    internal const int MaxConfigBytes = 4 * 1024 * 1024;
    internal static readonly IReadOnlySet<string> FieldNames = new HashSet<string>(StringComparer.Ordinal)
        { "theme", "tileTheme", "accent", "glassBackgroundOpacity", "language" };
    static readonly JsonWriterOptions WriteOptions = new() { Indented = true };

    internal static AppearancePreferences FromSettings(Settings settings) => new(
        settings.Theme != "graphite" ? Settings.NormalizeTileTheme(settings.Theme) : "system",
        Settings.NormalizeTileTheme(settings.TileTheme),
        ValidAccent(settings.Accent) ? settings.Accent.ToUpperInvariant() : "",
        Math.Clamp(settings.GlassBackgroundOpacity, 40, 95),
        Loc.Normalize(settings.Language) ?? "auto");

    internal static byte[] Encode(AppearancePreferences prefs)
    {
        Validate(prefs);
        using var output = new MemoryStream();
        using var json = new Utf8JsonWriter(output, WriteOptions);
        json.WriteStartObject();
        json.WriteString("schema", Schema);
        json.WriteStartObject("preferences");
        WriteFields(json, prefs);
        json.WriteEndObject();
        json.WriteEndObject();
        json.Flush();
        return output.ToArray();
    }

    internal static AppearancePreferences Decode(ReadOnlyMemory<byte> input)
    {
        if (input.Length is <= 0 or > MaxTransferBytes) throw Invalid("Use a preferences file of 4 KiB or smaller.");
        try
        {
            using var json = JsonDocument.Parse(WithoutBom(input), new JsonDocumentOptions { MaxDepth = 3 });
            var root = ReadObject(json.RootElement, new[] { "schema", "preferences" });
            if (GetString(root["schema"]) != Schema)
                throw Invalid("This file is not a supported CtxDrop appearance export.");
            var values = ReadObject(root["preferences"], FieldNames);
            var opacity = values["glassBackgroundOpacity"];
            if (opacity.ValueKind != JsonValueKind.Number || !opacity.TryGetInt32(out int number))
                throw Invalid("The background opacity must be a whole number.");
            var prefs = new AppearancePreferences(GetString(values["theme"]), GetString(values["tileTheme"]),
                GetString(values["accent"]), number, GetString(values["language"]));
            Validate(prefs);
            return prefs with { Accent = prefs.Accent.ToUpperInvariant() };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw Invalid("This file is not valid UTF-8 preferences JSON.");
        }
    }

    internal static AppearancePreferences ImportFile(string path) =>
        Decode(ReadBounded(OrdinaryJsonPath(path), MaxTransferBytes));

    internal static void ExportFile(string path, AppearancePreferences prefs)
    {
        path = OrdinaryJsonPath(path);
        if (PathIdentity.Comparer.Equals(path, Path.GetFullPath(AppPaths.ConfigFile)))
            throw Invalid("Choose a different file from the active settings profile.");
        WriteAtomic(path, Encode(prefs), overwrite: false);
    }

    static Dictionary<string, JsonElement> ReadObject(JsonElement element, IEnumerable<string> names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw Invalid("Expected an object in the preferences file.");
        var missing = new HashSet<string>(names, StringComparer.Ordinal);
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in element.EnumerateObject())
            if (!missing.Remove(p.Name)) throw Invalid("The preferences file contains an unknown or repeated setting.");
            else result.Add(p.Name, p.Value);
        if (missing.Count > 0) throw Invalid("The preferences file is missing a required setting.");
        return result;
    }

    static string GetString(JsonElement e) => e.ValueKind == JsonValueKind.String
        ? e.GetString()! : throw Invalid("Expected text in the preferences file.");

    static bool ValidAccent(string value) => value.Length == 0 ||
        value.Length == 7 && value[0] == '#' && value.AsSpan(1).ToArray().All(Uri.IsHexDigit);

    internal static void Validate(AppearancePreferences prefs)
    {
        if (prefs.Theme == "graphite" || Settings.NormalizeTileTheme(prefs.Theme) != prefs.Theme ||
            Settings.NormalizeTileTheme(prefs.TileTheme) != prefs.TileTheme)
            throw Invalid("The preferences file names a theme this version does not support.");
        if (!ValidAccent(prefs.Accent)) throw Invalid("The accent must be empty or a #RRGGBB color.");
        if (prefs.GlassOpacity is < 40 or > 95) throw Invalid("The background opacity must be 40 to 95 percent.");
        if (prefs.Language != "auto" && !Loc.Languages.Any(language => language.Code == prefs.Language))
            throw Invalid("The preferences file names a language this version does not support.");
    }

    internal static void WriteFields(Utf8JsonWriter json, AppearancePreferences prefs)
    {
        json.WriteString("theme", prefs.Theme);
        json.WriteString("tileTheme", prefs.TileTheme);
        json.WriteString("accent", prefs.Accent.ToUpperInvariant());
        json.WriteNumber("glassBackgroundOpacity", prefs.GlassOpacity);
        json.WriteString("language", prefs.Language);
    }

    internal static ReadOnlyMemory<byte> WithoutBom(ReadOnlyMemory<byte> bytes) =>
        bytes.Span.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ? bytes[3..] : bytes;

    internal static byte[] ReadBounded(string path, int maxBytes)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = input.Length;
        if (length > maxBytes) throw Invalid("This file exceeds the permitted size.");
        var bytes = new byte[(int)length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw Invalid("The file changed while it was being read. Try again.");
        return bytes;
    }

    /// <summary>Only ordinary local JSON files, never a cloud placeholder, device, or linked parent.</summary>
    internal static string OrdinaryJsonPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.GetExtension(full).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw Invalid("Choose a local .json file.");
        if (OperatingSystem.IsWindows())
        {
            if (full.StartsWith(@"\\", StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(full)!).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                throw Invalid("Choose a local file, not a network or device path.");
            string name = Path.GetFileName(full);
            string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (name.Contains(':') || stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem.Length == 4 && "0123456789¹²³".Contains(stem[3]))
                throw Invalid("Choose an ordinary file name, not a Windows device or stream name.");
        }
        // Check parents first. Looking up the leaf first could already traverse a linked directory.
        var components = new Stack<string>();
        for (string? candidate = full; candidate is not null; candidate = Path.GetDirectoryName(candidate))
            components.Push(candidate);
        foreach (string candidate in components)
        {
            FileAttributes attributes;
            try { attributes = File.GetAttributes(candidate); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if (Detector.IsCloudOnly(attributes) ||
                (attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw Invalid("Choose a file that is available locally and is not a link.");
        }
        return full;
    }

    internal static void WriteAtomic(string path, byte[] bytes, bool overwrite, Action? recheck = null)
    {
        var directory = Path.GetDirectoryName(path)!;
        var tmp = Path.Combine(directory, ".ctxdrop-appearance-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool owned = false;
        try
        {
            using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            recheck?.Invoke();
            File.Move(tmp, path, overwrite);
            owned = false;
        }
        finally
        {
            if (owned)
                try { File.Delete(tmp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    static InvalidDataException Invalid(string message) => new(message);
}
