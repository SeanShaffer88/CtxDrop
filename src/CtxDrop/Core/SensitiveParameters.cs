using System.Collections.Concurrent;
using System.Text;

namespace CtxDrop.Core;

/// <summary>One privacy boundary for sensitive parameter metadata, saved state, diagnostics and private input files.</summary>
public static class SensitiveParameters
{
    static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> Keys = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "password", "new_password", "password_file", "new_password_file" };
    static readonly AsyncLocal<RunSecrets?> Current = new();
    public const string Redacted = "[redacted]";

    /// <summary>Records metadata only. This never stores a parameter value or loads a pack assembly.</summary>
    public static void Register(DropAction action)
    {
        foreach (var p in action.Params.Where(p => p.Sensitive))
            Keys.GetOrAdd(action.Id, _ => new(StringComparer.OrdinalIgnoreCase)).TryAdd(p.Key, 0);
    }
    public static bool IsSensitive(string actionId, string key) => Reserved.Contains(key)
        || Keys.TryGetValue(actionId, out var keys) && keys.ContainsKey(key);
    public static bool HasSensitiveParameters(DropAction action)
    {
        Register(action);
        return action.Params.Any(p => p.Sensitive || IsSensitive(action.Id, p.Key));
    }
    public static bool HasSensitiveParameters(string actionId, IReadOnlyDictionary<string, string> values) =>
        Keys.TryGetValue(actionId, out var keys) && !keys.IsEmpty || values.Keys.Any(k => IsSensitive(actionId, k));
    public static Dictionary<string, string> ForPersistence(string actionId, IReadOnlyDictionary<string, string> values) =>
        values.Where(p => !IsSensitive(actionId, p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    public static Dictionary<string, string> ForPersistence(DropAction action, IReadOnlyDictionary<string, string> values)
    { Register(action); return ForPersistence(action.Id, values); }
    public static Dictionary<string, string> ForDisplay(DropAction action, IReadOnlyDictionary<string, string> values)
    { Register(action); return values.ToDictionary(p => p.Key, p => IsSensitive(action.Id, p.Key) ? Redacted : p.Value, StringComparer.Ordinal); }

    /// <summary>Removes sensitive fields from settings and presets before serialization, including known private-file keys.</summary>
    public static void ScrubSettings(Settings settings)
    {
        settings.LastParams ??= []; settings.ParameterPresets ??= [];
        foreach (var pair in settings.LastParams.ToArray()) settings.LastParams[pair.Key] = pair.Value is null ? [] : ForPersistence(pair.Key, pair.Value);
        foreach (var pair in settings.ParameterPresets.ToArray())
        {
            if (pair.Value is null) { settings.ParameterPresets.Remove(pair.Key); continue; }
            foreach (var preset in pair.Value.Where(p => p is not null)) preset.Values = preset.Values is null ? [] : ForPersistence(pair.Key, preset.Values);
        }
    }
    /// <summary>Registers run values for diagnostic redaction. Nested/parallel jobs have isolated async scopes.</summary>
    public static IDisposable BeginRun(DropAction action, IReadOnlyDictionary<string, string> values)
    {
        Register(action);
        var scope = new RunSecrets(Current.Value); Current.Value = scope;
        foreach (var pair in values.Where(p => IsSensitive(action.Id, p.Key))) scope.Add(pair.Value);
        return scope;
    }
    public static string Redact(string text)
    {
        for (var scope = Current.Value; scope is not null; scope = scope.Parent)
            foreach (var secret in scope.Values.OrderByDescending(s => s.Length))
                text = text.Replace(secret, Redacted, StringComparison.Ordinal);
        return text;
    }
    public static JobResult SafeResult(JobResult result) => result with
    {
        Message = result.Message is null ? null : Redact(result.Message),
        ClipboardText = result.ClipboardText is null ? null : Redact(result.ClipboardText),
        Failure = result.Failure is null ? null : result.Failure with { Message = Redact(result.Failure.Message) },
    };

    /// <summary>Reads at most 4 KiB of strict UTF-8 from an explicit local file. Removes a BOM and one final line terminator only.</summary>
    public static SecretFileValue ReadUtf8File(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new ToolException("Select an absolute path to the private password file.");
        if (OperatingSystem.IsWindows() && (path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)))
            throw new ToolException("Use a private password file on a local drive, not a network or device path.");
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length is <= 0 or > 4096) throw new ToolException("The private password file must exist and contain 1 to 4096 UTF-8 bytes.");
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length is <= 0 or > 4096) throw new ToolException("The private password file must contain 1 to 4096 UTF-8 bytes.");
            byte[] bytes = new byte[4097]; int used = 0, read;
            string value;
            try
            {
                while ((read = file.Read(bytes, used, bytes.Length - used)) > 0)
                { used += read; if (used > 4096) throw new ToolException("The private password file exceeds 4096 bytes."); }
                value = new UTF8Encoding(false, true).GetString(bytes, 0, used);
                if (value.StartsWith('\uFEFF')) value = value[1..];
            }
            finally { Array.Clear(bytes); }
            if (value.EndsWith("\r\n", StringComparison.Ordinal)) value = value[..^2];
            else if (value.EndsWith('\n') || value.EndsWith('\r')) value = value[..^1];
            if (value.Length == 0 || value.Contains('\0') || value.Contains('\n') || value.Contains('\r'))
                throw new ToolException("The private password file must contain one non-empty line without NUL characters.");
            Current.Value?.Add(value);
            Current.Value?.Add(path);
            return new SecretFileValue(value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or DecoderFallbackException or ArgumentException)
        { throw new ToolException("CtxDrop cannot read the private password file as bounded UTF-8 text."); }
    }
    sealed class RunSecrets(RunSecrets? parent) : IDisposable
    {
        readonly ConcurrentDictionary<string, byte> _values = new(StringComparer.Ordinal);
        public RunSecrets? Parent { get; } = parent;
        public IEnumerable<string> Values => _values.Keys;
        public void Add(string value) { if (!string.IsNullOrEmpty(value)) _values.TryAdd(value, 0); }
        public void Dispose() { Current.Value = Parent; _values.Clear(); }
    }
    /// <summary>Short-lived access to a secret. .NET strings cannot be guaranteed to be wiped from process memory.</summary>
    public sealed class SecretFileValue : IDisposable
    {
        internal SecretFileValue(string value) => Value = value;
        public string Value { get; private set; }
        public void Dispose() => Value = "";
    }
}
