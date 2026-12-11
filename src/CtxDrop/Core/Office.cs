namespace CtxDrop.Core;

/// <summary>
/// Document conversions through LibreOffice, run headless. LibreOffice is optional: CtxDrop
/// only finds it (it's ~350 MB, so we never download it) and points the user to it.
/// </summary>
public static class OfficeLocator
{
    public const string WingetId = "TheDocumentFoundation.LibreOffice";
    public const string DownloadUrl = "https://www.libreoffice.org/download/download-libreoffice/";

    /// <summary>Configured path, then the standard install folders, then PATH and package-manager shims.</summary>
    public static string? Find(Settings s)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var configured = string.IsNullOrWhiteSpace(s.OfficePath) ? null : Environment.ExpandEnvironmentVariables(s.OfficePath.Trim().Trim('"'));
        if (configured != null && Directory.Exists(configured)) configured = InProgramDir(configured);

        var candidates = new List<string?> { configured };
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            candidates.Add(InProgramDir(Path.Combine(root, "LibreOffice", "program")));
        }
        candidates.Add(InProgramDir(Path.Combine(profile, "scoop", "apps", "libreoffice", "current", "LibreOffice", "program")));
        if (!OperatingSystem.IsWindows())
        {
            candidates.Add(ExeResolver.FromPath("soffice"));
            if (OperatingSystem.IsMacOS()) candidates.Add("/Applications/LibreOffice.app/Contents/MacOS/soffice");
        }
        candidates.Add(ExeResolver.FromPath("soffice.com"));
        candidates.Add(ExeResolver.FromPath("soffice.exe"));
        return candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
    }

    /// <summary>soffice.com waits for the conversion and reports on the console; soffice.exe is the fallback.</summary>
    static string? InProgramDir(string dir)
    {
        foreach (var name in OperatingSystem.IsWindows() ? new[] { "soffice.com", "soffice.exe" } : new[] { "soffice" })
        {
            var p = Path.Combine(dir, name);
            if (File.Exists(p)) return p;
        }
        return null;
    }
}

/// <summary>A LibreOffice export: the file extension and the filter that writes it.</summary>
public sealed record OfficeTarget(string Ext, string Filter)
{
    public static readonly OfficeTarget Pdf = new(".pdf", "pdf");
    public static readonly OfficeTarget Docx = new(".docx", "docx:MS Word 2007 XML");
    public static readonly OfficeTarget Odt = new(".odt", "odt");
    public static readonly OfficeTarget Rtf = new(".rtf", "rtf:Rich Text Format");
    public static readonly OfficeTarget Txt = new(".txt", "txt:Text (encoded):UTF8");
    public static readonly OfficeTarget Html = new(".html", "html:XHTML Writer File:UTF8");
    public static readonly OfficeTarget Xlsx = new(".xlsx", "xlsx:Calc MS Excel 2007 XML");
    public static readonly OfficeTarget Ods = new(".ods", "ods");
    /// <summary>Comma separated, double-quoted text, UTF-8 (76); the first sheet only.</summary>
    public static readonly OfficeTarget Csv = new(".csv", "csv:Text - txt - csv (StarCalc):44,34,76,1");
    public static readonly OfficeTarget Pptx = new(".pptx", "pptx:Impress MS PowerPoint 2007 XML");
    public static readonly OfficeTarget Odp = new(".odp", "odp");
    /// <summary>Flat (single-file XML) OpenDocument, read by <see cref="OfficeText"/> for comparisons.</summary>
    public static readonly OfficeTarget Fods = new(".fods", "fods");
    public static readonly OfficeTarget Fodp = new(".fodp", "fodp");
    /// <summary>A PDF opens in Draw, one text box per run of text with its position.</summary>
    public static readonly OfficeTarget Fodg = new(".fodg", "fodg");
}

public static class Office
{
    /// <summary>
    /// Arguments for one conversion. Each run gets its own throwaway LibreOffice profile, so it
    /// works while the user has LibreOffice open and parallel jobs don't fight over one profile.
    /// </summary>
    public static List<string> Args(string input, string outDir, OfficeTarget target, string profileDir) =>
    [
        "-env:UserInstallation=" + new Uri(Path.GetFullPath(profileDir) + Path.DirectorySeparatorChar).AbsoluteUri,
        "--headless", "--invisible", "--nologo", "--nodefault", "--nofirststartwizard", "--nolockcheck", "--norestore",
        "--convert-to", target.Filter,
        "--outdir", outDir,
        input,
    ];

    /// <summary>
    /// How long one conversion may take. LibreOffice prints nothing while it converts, so this is a time limit, not
    /// a "no output" check: 5 minutes plus 2 per 10 MB of input, at most an hour. It only catches a stuck LibreOffice;
    /// the user can cancel at any time.
    /// </summary>
    public static TimeSpan TimeLimit(long inputBytes)
    {
        double minutes = 5 + 2.0 * Math.Max(0, inputBytes) / (10 * 1024 * 1024);
        return TimeSpan.FromMinutes(Math.Min(60, Math.Ceiling(minutes)));
    }

    public static string TimedOut(TimeSpan limit) => string.Format(CultureInfo.InvariantCulture,
        "LibreOffice did not complete in {0} minutes, so CtxDrop stopped it. The file can be damaged, or too large to convert here.",
        (int)limit.TotalMinutes);

    /// <summary>Converts <paramref name="input"/> and moves the result to <paramref name="output"/>.</summary>
    public static async Task ConvertAsync(string soffice, string input, OfficeTarget target, string output,
        IProgress<double>? progress, CancellationToken ct)
    {
        var work = Path.Combine(Path.GetTempPath(), "ctxdrop-office-" + Guid.NewGuid().ToString("N")[..10]);
        var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(outDir);
        try
        {
            progress?.Report(0.1);
            // LibreOffice names the output after the input; copying under a plain name avoids
            // trouble with odd characters and with inputs that already have the target extension.
            var src = Path.Combine(work, "input" + Path.GetExtension(input).ToLowerInvariant());
            File.Copy(input, src);
            var limit = TimeLimit(new FileInfo(src).Length);
            var r = await ProcessRunner.RunAsync(soffice, Args(src, outDir, target, Path.Combine(work, "profile")),
                null, null, limit, ct, work).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var produced = Path.Combine(outDir, "input" + target.Ext);
            if (!File.Exists(produced))
            {
                var why = r.Stalled ? TimedOut(limit)
                    : r.StderrTail.Count > 0 ? string.Join(" · ", r.StderrTail.TakeLast(2))
                    : $"LibreOffice cannot convert this file (exit code {r.ExitCode}).";
                throw new ToolException(why);
            }
            File.Move(produced, output, overwrite: true);
            progress?.Report(0.95);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
