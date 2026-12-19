using System.Text.Json;

namespace CtxDrop.Core;

public static partial class SettingsStore
{
    static readonly JsonDocumentOptions ProfileJson = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Read the appearance snapshot to show in a review. Never initializes a profile.</summary>
    internal static AppearancePreferences ReviewAppearance(string? configPath = null)
    {
        lock (Gate)
        {
            using var profile = OpenAppearanceProfile(ReadProfileBytes(configPath ?? AppPaths.ConfigFile));
            return AppearanceTransfer.FromSettings(ReadAppearanceProfile(profile));
        }
    }

    /// <summary>
    /// Apply only reviewed fields, merging with current nonappearance settings. A changed
    /// appearance snapshot needs a fresh user review; a canceled dialog must never call this.
    /// </summary>
    internal static bool ApplyReviewedAppearance(AppearancePreferences reviewed,
        AppearancePreferences proposed, string? configPath = null)
    {
        AppearanceTransfer.Validate(proposed);
        configPath = AppearanceTransfer.OrdinaryJsonPath(configPath ?? AppPaths.ConfigFile);
        lock (Gate)
        {
            var original = ReadProfileBytes(configPath);
            using var profile = OpenAppearanceProfile(original);
            var latest = ReadAppearanceProfile(profile);
            if (reviewed != AppearanceTransfer.FromSettings(latest))
                throw new InvalidDataException("The saved appearance preferences changed during review. Review the import again.");
            if (reviewed == proposed) return false;

            // Do not serialize Settings back to disk here: its normalization and serializer
            // would rewrite unrelated fields and lose values from a newer version.
            using var output = new MemoryStream();
            using (var json = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                foreach (var property in profile.RootElement.EnumerateObject())
                {
                    if (AppearanceTransfer.FieldNames.Contains(property.Name)) continue;
                    json.WritePropertyName(property.Name);
                    json.WriteRawValue(property.Value.GetRawText(), skipInputValidation: true);
                }
                AppearanceTransfer.WriteFields(json, proposed);
                json.WriteEndObject();
            }
            if (output.Length > AppearanceTransfer.MaxConfigBytes)
                throw new InvalidDataException("The resulting settings profile would exceed the permitted size.");

            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            AppearanceTransfer.WriteAtomic(configPath, output.ToArray(), overwrite: original is not null, recheck: () =>
            {
                var beforeCommit = ReadProfileBytes(configPath);
                if ((original is null) != (beforeCommit is null) ||
                    original is not null && !original.AsSpan().SequenceEqual(beforeCommit))
                    throw new InvalidDataException("The settings profile changed during import. No preferences were imported.");
            });
            return true;
        }
    }

    static JsonDocument OpenAppearanceProfile(byte[]? original)
    {
        var bytes = original ?? JsonSerializer.SerializeToUtf8Bytes(new Settings
        {
            Theme = "glass", TileTheme = "glass", FileClick = new() { Enabled = true },
        }, Options);
        return JsonDocument.Parse(AppearanceTransfer.WithoutBom(bytes), ProfileJson);
    }

    static Settings ReadAppearanceProfile(JsonDocument profile)
    {
        if (profile.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The active settings profile is not a settings object.");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in profile.RootElement.EnumerateObject())
            if (!fields.Add(property.Name))
                throw new InvalidDataException("The active settings profile has repeated settings. No preferences were imported.");
        var latest = profile.RootElement.Deserialize<Settings>(Options)
            ?? throw new InvalidDataException("The active settings profile cannot be read.");
        latest.Normalize();
        return latest;
    }

    static byte[]? ReadProfileBytes(string path)
    {
        try { return AppearanceTransfer.ReadBounded(AppearanceTransfer.OrdinaryJsonPath(path), AppearanceTransfer.MaxConfigBytes); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
