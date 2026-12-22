using System.Text;

namespace CtxDrop.Core;

public static class Template
{
    /// <summary>Replaces {name} placeholders inside one argument. "{{" and "}}" are literal braces. Unknown names stay as-is.</summary>
    public static string Expand(string arg, IReadOnlyDictionary<string, string> vars)
    {
        var sb = new StringBuilder(arg.Length);
        for (int i = 0; i < arg.Length; i++)
        {
            char c = arg[i];
            if (c == '{' && i + 1 < arg.Length && arg[i + 1] == '{') { sb.Append('{'); i++; continue; }
            if (c == '}' && i + 1 < arg.Length && arg[i + 1] == '}') { sb.Append('}'); i++; continue; }
            if (c == '{')
            {
                int end = arg.IndexOf('}', i + 1);
                if (end > i && vars.TryGetValue(arg[(i + 1)..end], out var v)) { sb.Append(v); i = end; continue; }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}

public static class ExeResolver
{
    /// <summary>
    /// Resolves a program the way a careful user expects: an absolute path must exist; a bare
    /// name is searched on PATH only — never the current or dropped-file folder.
    /// </summary>
    public static string? Resolve(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return null;
        exe = Environment.ExpandEnvironmentVariables(exe.Trim().Trim('"'));
        if (Path.IsPathFullyQualified(exe)) return File.Exists(exe) ? exe : null;
        if (exe.IndexOfAny(['\\', '/']) >= 0) return null; // relative paths are ambiguous: refuse
        return FromPath(exe);
    }

    public static string? FromPath(string name)
    {
        var names = OperatingSystem.IsWindows()
            ? (Path.HasExtension(name) ? [name] : new[] { name + ".exe", name })
            : new[] { name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name };
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var d = dir.Trim().Trim('"');
            if (!Path.IsPathFullyQualified(d)) continue;
            foreach (var n in names)
            {
                var candidate = Path.Combine(d, n);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }
}

public static class Fmt
{
    public static string Bytes(long b) => b switch
    {
        < 1024 => $"{b} B",
        < 1024 * 1024 => $"{b / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{b / (1024.0 * 1024):0.#} MB",
        _ => $"{b / (1024.0 * 1024 * 1024):0.##} GB",
    };

    public static string Plural(int n, string one, string? many = null) => n == 1 ? $"1 {one}" : $"{n} {many ?? one + "s"}";
}

internal enum WatchDiagnostic
{
    ListFailed, ResumeFailed, WatcherError, WatcherRestarted, RestartFailed,
    FolderMissing, FolderReturned, ReturnedFolderRestartFailed, ProcessFailed,
    CheckFailed, FileSkipped, FileRunning, FileUnavailable, FileUnstable
}

public static class Log
{
    static readonly object Gate = new();
    internal static readonly AsyncLocal<string?> PathOverrideForTests = new();

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    // Job diagnostics use bounded identifiers, never exception text, stack traces,
    // input paths, output locations, user labels, parameters, or tool output.
    internal static void JobFailed(string actionId, JobFailureKind kind, Exception exception) =>
        Write("ERROR", $"job_failure action={SafeJobAction(actionId)} phase=execute code={new JobFailure(kind, "").Code} exception={ExceptionClass(exception)}");

    internal static void JobOutputRejected(string actionId) =>
        Write("ERROR", $"job_failure action={SafeJobAction(actionId)} phase=verify code=output_rejected");

    // Watch diagnostics contain only fixed event identifiers and an approved exception class.
    // The local queue and job history still retain the exact paths needed for processing.
    internal static void WatchEvent(WatchDiagnostic code, Exception? exception = null)
    {
        string level = code is WatchDiagnostic.ListFailed or WatchDiagnostic.ResumeFailed or
            WatchDiagnostic.WatcherError or WatchDiagnostic.RestartFailed or WatchDiagnostic.ReturnedFolderRestartFailed or
            WatchDiagnostic.ProcessFailed or WatchDiagnostic.CheckFailed ? "ERROR" : "INFO";
        Write(level, $"watch_event code={code}" + (exception is null ? "" : $" exception={ExceptionClass(exception)}"));
    }

    static string SafeJobAction(string id)
    {
        // Saved chain IDs are derived from user names, unlike built-in identifiers.
        if (id.StartsWith("chain.", StringComparison.OrdinalIgnoreCase)) return "chain";
        if (id.StartsWith("custom.", StringComparison.OrdinalIgnoreCase)) return "custom";
        return id.Length is > 0 and <= 96 && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') ? id : "other";
    }

    static string ExceptionClass(Exception exception) => exception switch
    {
        ToolException => nameof(ToolException),
        FileNotFoundException => nameof(FileNotFoundException),
        DirectoryNotFoundException => nameof(DirectoryNotFoundException),
        IOException => nameof(IOException),
        UnauthorizedAccessException => nameof(UnauthorizedAccessException),
        HttpRequestException => nameof(HttpRequestException),
        ArgumentException => nameof(ArgumentException),
        InvalidOperationException => nameof(InvalidOperationException),
        _ => nameof(Exception),
    };

    static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                var file = PathOverrideForTests.Value ?? AppPaths.LogFile;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var fi = new FileInfo(file);
                if (fi.Exists && fi.Length > 1_000_000) File.Move(file, file + ".old", overwrite: true);
                File.AppendAllText(file,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [{Environment.ProcessId}] {SecretRedactor.Redact(SensitiveParameters.Redact(message))}{Environment.NewLine}");
            }
        }
        catch (Exception) { /* Logging must never replace the original operation's result. */ }
    }
}
