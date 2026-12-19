using System.Text;
using System.Text.Json;
using System.Security.Cryptography;

namespace CtxDrop.Core;

internal static partial class Handlers
{
    public static async Task SpeechSubtitles(JobContext c, CancellationToken ct)
    {
        string format = c.Str("subtitle_format") == "vtt" ? "vtt" : "srt";
        var output = c.NewSuffixed("_speech", "." + format);
        var hash = await LocalWhisper.RunAsync(c.Item.Path, c.Str("model"), c.Str("language") is { Length: > 0 } language ? language : "en",
            format, output.TempPath, c.Settings, TimeSpan.FromMinutes(10), ct);
        c.Message = "Speech subtitles saved. Local model SHA-256: " + hash;
    }

    public static async Task SpeechTranscript(JobContext c, CancellationToken ct)
    {
        var output = c.NewSuffixed("_transcript", ".txt");
        await LocalWhisper.RunAsync(c.Item.Path, c.Str("model"), c.Str("language") is { Length: > 0 } language ? language : "en",
            "txt", output.TempPath, c.Settings, TimeSpan.FromMinutes(10), ct);
        c.Message = "Speech transcript saved. Check the text for recognition errors.";
    }

    public static async Task UmiOcr(JobContext c, CancellationToken ct)
    {
        string endpoint = LocalUmiClient.Configured(c.Settings) ?? throw new ToolException("Configure DependencyPaths.umi-ocr with an explicit loopback HTTP URL. Start Umi-OCR's local service yourself.");
        var text = await LocalUmiClient.ReadAsync(endpoint, c.Item.Path, ct);
        if (string.IsNullOrWhiteSpace(text)) { c.Skip("The local Umi-OCR server found no text."); return; }
        await File.WriteAllTextAsync(c.NewSuffixed("_umi_ocr", ".txt").TempPath, text, ct);
    }

    public static async Task GrammarReport(JobContext c, CancellationToken ct)
    {
        if (c.Item.Size > 16L * 1024 * 1024) throw new ToolException("The grammar report accepts text files up to 16 MiB.");
        var jar = RequireEngine(Capability.LanguageTool, c.Settings);
        var java = c.Settings.DependencyPaths.TryGetValue("java", out var configured) && Path.IsPathFullyQualified(configured) && File.Exists(configured)
            ? configured : ExeResolver.FromPath(OperatingSystem.IsWindows() ? "java.exe" : "java") ?? throw new ToolException("Local LanguageTool needs Java. Configure DependencyPaths.java if Java is not on PATH.");
        string language = c.Str("grammar_language") is { Length: > 0 } selected ? selected : "en-US";
        if (language.Length > 12 || language.Any(ch => !char.IsAsciiLetter(ch) && ch != '-')) throw new ToolException("Use a LanguageTool language code such as en-US.");
        using var work = new EngineWork("grammar");
        var normalized = System.IO.Path.Combine(work.Path, "source.txt");
        await File.WriteAllTextAsync(normalized, await ReadUtilityText(c, ct), new UTF8Encoding(false), ct);
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(java,
            ["-Xmx512m", "-Duser.home=" + work.Path, "-Djava.io.tmpdir=" + work.Path, "-jar", jar, "--json", "-l", language, normalized],
            line => text.AppendLine(line), null, TimeSpan.FromMinutes(2), ct, workingDir: work.Path, limits: new(TimeSpan.FromMinutes(5), 8 * 1024 * 1024));
        if (result.ExitCode != 0) throw new ToolException("The local LanguageTool CLI could not create the grammar report.");
        using var report = JsonDocument.Parse(text.ToString(), new JsonDocumentOptions { MaxDepth = 64 });
        if (!report.RootElement.TryGetProperty("matches", out var matches) || matches.ValueKind != JsonValueKind.Array) throw new ToolException("LanguageTool returned no valid matches array.");
        await File.WriteAllTextAsync(c.NewSuffixed("_grammar", ".json").TempPath, text.ToString(), ct);
        c.Message = Fmt.Plural(matches.GetArrayLength(), "grammar match") + ". Review suggestions before you change the source.";
    }

    public static async Task UpscaleLocal(JobContext c, CancellationToken ct)
    {
        var exe = RequireEngine(Capability.RealEsrgan, c.Settings);
        var models = ModelDirectory(c.Str("esrgan_models"));
        var name = c.Str("esrgan_model") is { Length: > 0 } selected ? selected : "realesrgan-x4plus";
        if (name.Length > 80 || name.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_'))) throw new ToolException("Use a local Real-ESRGAN model name without a path.");
        int scale = Math.Clamp(c.Int("upscale", 4), 2, 4);
        string modelStem = ValidateUpscaleModelPath(models, name, scale);
        if (!File.Exists(System.IO.Path.Combine(models, modelStem + ".param")) || !File.Exists(System.IO.Path.Combine(models, modelStem + ".bin"))) throw new ToolException("The selected Real-ESRGAN .param and .bin model files are missing.");
        var probe = await EngineDimensions(c.Item.Path, c.Settings, ct);
        if ((long)probe.W * probe.H * scale * scale > 20_000_000) throw new ToolException("The upscaled image would exceed 20 million pixels.");
        var output = c.NewSuffixed("_upscaled", ".png");
        using var work = new EngineWork("upscale");
        await RequireSuccess(exe, ["-i", c.Item.Path, "-o", output.TempPath, "-m", models, "-n", name, "-s", scale.ToString(CultureInfo.InvariantCulture), "-f", "png", "-j", "1:1:1"], work.Path, ct);
        var actual = await EngineDimensions(output.TempPath, c.Settings, ct);
        if (actual != (probe.W * scale, probe.H * scale)) throw new ToolException("The local upscaler returned unexpected dimensions.");
    }

    public static async Task RemoveBackgroundLocal(JobContext c, CancellationToken ct)
    {
        var exe = RequireEngine(Capability.BackgroundRemoval, c.Settings);
        var model = ModelFile(c.Str("onnx_model")); var hash = c.Str("onnx_sha256");
        if (hash.Length != 64 || hash.Any(ch => !Uri.IsHexDigit(ch))) throw new ToolException("Supply the expected ONNX model SHA-256.");
        var output = c.NewSuffixed("_transparent", ".png");
        using var work = new EngineWork("background");
        await RequireSuccess(exe, ["--input", c.Item.Path, "--output", output.TempPath, "--model", model, "--model-sha256", hash, "--ffmpeg", c.FfmpegExe, "--work-dir", work.Path], work.Path, ct);
        _ = await EngineDimensions(output.TempPath, c.Settings, ct);
    }

    public static async Task MinerLayoutLocal(JobContext c, CancellationToken ct)
    {
        if (!ActionRegistry.SupportsMinerInput(c.Item)) throw new ToolException("Local MinerU accepts PDF and supported DOC/DOCX, XLS/XLSX, PPT/PPTX, RTF or OpenDocument files.");
        var exe = RequireEngine(Capability.MinerU, c.Settings); var models = ModelDirectory(c.Str("mineru_models"));
        string python = MinerPython(exe);
        string requested = c.Str("mineru_tier") is { Length: > 0 } chosen ? chosen : "basic";
        if (requested is not ("basic" or "flash")) throw new ToolException("Choose the local Basic or Flash tier.");
        string tier = c.Item.Format == "pdf" ? requested : "flash";
        if (c.Item.Size > 64L * 1024 * 1024) throw new ToolException("Local layout analysis accepts files up to 64 MiB.");
        using var work = new EngineWork("layout");
        var input = await MinerInputAsync(c.Item, work.Path, ct);
        var config = System.IO.Path.Combine(work.Path, "config.yaml");
        await File.WriteAllTextAsync(config, MinerConfiguration(models), ct);
        var environment = OfflineEnvironment("MINERU_");
        environment["MINERU_CONFIG"] = config; environment["MINERU_HOME"] = work.Path; environment["MINERU_MODEL_SOURCE"] = "local";
        environment["MINERU_MODEL_SMALL_BACKEND"] = "onnx";
        environment["MINERU_TELEMETRY_DISABLED"] = "1"; environment["MINERU_UPDATE_CHECK_ENABLED"] = "false";
        environment["MINERU_MODEL_ONNX_DEVICE"] = "cpu";
        if (tier == "flash") environment["MINERU_FLASH_LAYOUT_CONFIDENCE_THRESHOLD"] = "0";
        var output = c.NewFolder("_layout"); Directory.CreateDirectory(output.TempPath);
        var markdown = System.IO.Path.Combine(output.TempPath, "document.md");
        await RequireSuccess(python, ["-I", "-c", MinerBootstrap, "parse", input, "-o", markdown, "--tier", tier, "--ocr-mode", tier == "flash" ? "txt" : "auto"], work.Path, ct, environment, output.TempPath);
        if (!File.Exists(markdown) || new FileInfo(markdown).Length is < 1 or > 64L * 1024 * 1024)
            throw new ToolException("MinerU did not produce Markdown within the context output limit.");
        ValidateEngineFolder(output.TempPath);
        c.Message = tier == "flash" ? "Native Flash parsing saved. This tier does not perform model-based layout reconstruction." : "Local Basic layout parsing saved.";
    }

    internal static async Task<string> MinerInputAsync(InputItem item, string work, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!ActionRegistry.SupportsMinerInput(item)) throw new ToolException("This file format is not supported by local MinerU.");
        // Freeze every admitted document so a later writer cannot bypass the advertised byte limit.
        // MinerU dispatches by extension: a signature-detected PDF must retain its actual format even when renamed .txt.
        await using var guard = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        long length = guard.Length;
        if (length < 1 || length > 64L * 1024 * 1024 || length != item.Size) throw new ToolException("The document changed or exceeds the 64 MiB layout limit.");
        var stamp = File.GetLastWriteTimeUtc(guard.SafeFileHandle);
        if (item.Format == "pdf")
        {
            if (length < 5) throw new ToolException("The source no longer has a PDF signature.");
            var header = new byte[5]; await guard.ReadExactlyAsync(header, ct);
            if (!header.AsSpan().SequenceEqual("%PDF-"u8)) throw new ToolException("The source no longer has a PDF signature.");
            guard.Position = 0;
        }
        // Keep the native format extension while the canonical watch filter excludes the private stage.
        string operationName = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(work));
        string operationTag = operationName[(operationName.LastIndexOf('-') + 1)..];
        if (!Guid.TryParseExact(operationTag, "N", out var operationId)) throw new InvalidOperationException("MinerU input staging requires a unique operation directory.");
        var destination = System.IO.Path.Combine(work, $"input.ctxdrop-{operationId:N}.partial" + (item.Format == "pdf" ? ".pdf" : item.Ext));
        long copied = await ContextObjects.CopyBoundedAsync(item.Path, destination, 64L * 1024 * 1024, ct);
        await using var frozen = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        var sourceHash = await SHA256.HashDataAsync(guard, ct);
        var frozenHash = await SHA256.HashDataAsync(frozen, ct);
        if (copied != length || guard.Length != length || File.GetLastWriteTimeUtc(guard.SafeFileHandle) != stamp ||
            !CryptographicOperations.FixedTimeEquals(sourceHash, frozenHash)) throw new ToolException("The source changed while its document snapshot was prepared.");
        return destination;
    }

    public static async Task SeparateStemsLocal(JobContext c, CancellationToken ct)
    {
        var exe = RequireEngine(Capability.Demucs, c.Settings); var repository = ModelDirectory(c.Str("demucs_repo"));
        string name = c.Str("demucs_model");
        if (name.Length != 8 || name.Any(ch => !Uri.IsHexDigit(ch))) throw new ToolException("Supply an eight-character local Demucs model signature.");
        if (!c.Bool("trust_demucs_model")) throw new ToolException("Demucs PyTorch models can run code. Confirm that you trust this local model and supply its expected SHA-256.");
        var weights = Directory.EnumerateFiles(repository, "*.th").Where(p => System.IO.Path.GetFileName(p).StartsWith(name + "-", StringComparison.OrdinalIgnoreCase)
            || System.IO.Path.GetFileNameWithoutExtension(p).Equals(name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (weights.Length != 1) throw new ToolException("The local Demucs repository must contain exactly one matching model file for this signature.");
        var expected = c.Str("demucs_sha256");
        if (c.Item.Size > 64L * 1024 * 1024) throw new ToolException("Stem separation accepts input files up to 64 MiB.");
        await RequireAudioDuration(c.Item.Path, c.Settings, ct);
        using var work = new EngineWork("stems");
        string frozenRepository = System.IO.Path.Combine(work.Path, "models"); Directory.CreateDirectory(frozenRepository);
        string frozenWeights = System.IO.Path.Combine(frozenRepository, System.IO.Path.GetFileName(weights[0]));
        await ContextObjects.CopyBoundedAsync(weights[0], frozenWeights, 2L * 1024 * 1024 * 1024, ct);
        _ = await LocalModelIdentity.VerifyAsync(frozenWeights, expected, 2L * 1024 * 1024 * 1024, ct);
        string prepared = System.IO.Path.Combine(work.Path, "audio.wav");
        var preparation = await ProcessRunner.RunAsync(c.FfmpegExe,
            ["-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-i", c.Item.Path, "-map", "0:a:0", "-vn", "-ac", "2", "-ar", "44100", "-c:a", "pcm_s16le", "-fs", "268435456", prepared],
            null, null, TimeSpan.FromMinutes(2), ct, limits: new(TimeSpan.FromMinutes(5), 1024 * 1024));
        if (preparation.ExitCode != 0 || !File.Exists(prepared) || new FileInfo(prepared).Length >= 268435456)
            throw new ToolException("Stem separation could not prepare audio within its 256 MiB limit.");
        var output = c.NewFolder("_stems"); Directory.CreateDirectory(output.TempPath);
        var environment = OfflineEnvironment(); environment["TORCH_HOME"] = work.Path;
        // This legacy pickle loader is enabled only after explicit trust plus the selected file's SHA-256 check.
        environment["TORCH_FORCE_NO_WEIGHTS_ONLY_LOAD"] = "1";
        environment["PATH"] = System.IO.Path.GetDirectoryName(c.FfmpegExe) + System.IO.Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        await RequireSuccess(exe, ["--repo", frozenRepository, "-n", name, "--device", "cpu", "--shifts", "0", "--segment", "7", "--jobs", "0", "-o", output.TempPath, prepared], work.Path, ct, environment, output.TempPath);
        _ = await LocalModelIdentity.VerifyAsync(frozenWeights, expected, 2L * 1024 * 1024 * 1024, ct);
        ValidateEngineFolder(output.TempPath);
    }

    internal static string RequireEngine(Capability capability, Settings settings)
    {
        var path = ToolResolver.Resolve(capability, settings);
        return path is not null && Path.IsPathFullyQualified(path) ? path
            : throw new ToolException($"This action needs the local {ToolCatalog.For(capability)?.DisplayName}. Configure its absolute path in DependencyPaths. CtxDrop does not download it.");
    }
    internal static string ValidateUpscaleModelPath(string models, string name, int scale)
    {
        string stem = name == "realesr-animevideov3" ? name + "-x" + scale.ToString(CultureInfo.InvariantCulture) : name;
        // The stock 0.2 CLI uses fixed 256-byte native model-path buffers on Unix.
        if (Encoding.UTF8.GetByteCount(System.IO.Path.Combine(models, stem + ".param")) >= 240)
            throw new ToolException("The selected Real-ESRGAN model path is too long for its native CLI. Choose a shorter local model directory.");
        if (name != "realesr-animevideov3" && scale != 4)
            throw new ToolException("The x4 model family needs scale four. Use an animevideov3 scale-specific model for two or three times enlargement.");
        return stem;
    }
    internal static string MinerConfiguration(string models) => "model:\n  source: local\n  base_dir: " + JsonSerializer.Serialize(models)
        + "\n  small_backend: onnx\n  onnx_device: cpu\n  vlm:\n    server_url: ''\n";
    // Scoped environment precedes native initialization; the API also disables legacy runtime events before model work.
    internal const string MinerBootstrap = "import sys; import onnxruntime; onnxruntime.disable_telemetry_events(); from mineru.kit.main import main; sys.argv[0]='mineru-kit'; main()";
    internal static string MinerPython(string engine)
    {
        string? directory = System.IO.Path.GetDirectoryName(engine);
        if (directory is not null)
            foreach (string name in OperatingSystem.IsWindows() ? new[] { "python.exe" } : new[] { "python", "python3" })
            { string path = System.IO.Path.Combine(directory, name); if (File.Exists(path)) return path; }
        throw new ToolException("Select mineru-kit from its local Python environment. Its sibling Python executable is required to disable runtime telemetry before parsing; CtxDrop does not search another global Python installation.");
    }
    static string ModelFile(string value) => Path.IsPathFullyQualified(value) && File.Exists(value) ? value : throw new ToolException("Select an existing absolute local model file.");
    static string ModelDirectory(string value) => Path.IsPathFullyQualified(value) && Directory.Exists(value) ? value : throw new ToolException("Select an existing absolute local model directory. CtxDrop does not download model files.");

    static async Task RequireSuccess(string exe, string[] args, string work, CancellationToken ct, IReadOnlyDictionary<string, string?>? environment = null, string? outputDirectory = null)
    {
        using var guard = outputDirectory is null ? null : new EngineOutputGuard(outputDirectory, ct);
        ProcessResult result;
        try
        {
            result = await ProcessRunner.RunAsync(exe, args, null, null, TimeSpan.FromMinutes(3), guard?.Token ?? ct, workingDir: work,
                limits: new(TimeSpan.FromMinutes(15), 8 * 1024 * 1024), environment: environment);
        }
        catch (OperationCanceledException) when (guard?.Failure is not null) { throw new ToolException(guard.Failure); }
        if (guard?.Failure is { } failure) throw new ToolException(failure);
        if (result.ExitCode != 0) throw new ToolException("The selected local engine failed. Check its version, model files and documented command-line interface.");
    }

    static async Task<(int W, int H)> EngineDimensions(string path, Settings settings, CancellationToken ct)
    {
        var probe = FfmpegLocator.FindProbe(settings) ?? throw new ToolException("This optional image action needs ffprobe beside FFmpeg or in the tools cache.");
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "json", path],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024, 8192));
        if (result.ExitCode != 0) throw new ToolException("ffprobe could not inspect the optional image input or output.");
        using var json = JsonDocument.Parse(text.ToString());
        var stream = json.RootElement.GetProperty("streams").EnumerateArray().First();
        int width = stream.GetProperty("width").GetInt32(), height = stream.GetProperty("height").GetInt32();
        if (width <= 0 || height <= 0 || (long)width * height > 20_000_000) throw new ToolException("The optional image exceeds 20 million pixels.");
        return (width, height);
    }

    static async Task RequireAudioDuration(string path, Settings settings, CancellationToken ct)
    {
        var probe = FfmpegLocator.FindProbe(settings) ?? throw new ToolException("Stem separation needs ffprobe for duration preflight.");
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file,pipe", "-show_entries", "format=duration", "-of", "json", path],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024, 8192));
        double duration = result.ExitCode == 0 ? AudiobookChapters.ParseDuration(text.ToString()) : 0;
        if (!double.IsFinite(duration) || duration <= 0 || duration > 1800) throw new ToolException("Stem separation needs a known audio duration of at most 30 minutes.");
    }

    static Dictionary<string, string?> OfflineEnvironment(string? clearPrefix = null)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (clearPrefix is not null) foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            if (entry.Key is string key && key.StartsWith(clearPrefix, StringComparison.OrdinalIgnoreCase)) result[key] = null;
        result["HF_HUB_OFFLINE"] = "1"; result["TRANSFORMERS_OFFLINE"] = "1"; result["HF_DATASETS_OFFLINE"] = "1";
        result["ORT_DISABLE_TELEMETRY"] = "1";
        result["OMP_NUM_THREADS"] = "1"; result["MKL_NUM_THREADS"] = "1";
        return result;
    }

    static void ValidateEngineFolder(string path, bool requireFiles = true)
    {
        long bytes = 0; int files = 0, entries = 0;
        var pending = new Stack<(string Path, int Depth)>(); pending.Push((path, 0));
        while (pending.TryPop(out var directory))
        foreach (var file in Directory.EnumerateFileSystemEntries(directory.Path))
        {
            if (++entries > 1000 || directory.Depth > 8) throw new ToolException("The engine output exceeds the folder entry or depth limit.");
            var attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0) throw new ToolException("The engine output contains an unsupported link.");
            if ((attributes & FileAttributes.Directory) != 0) pending.Push((file, directory.Depth + 1));
            else { bytes += new FileInfo(file).Length; if (++files > 1000 || bytes > 512L * 1024 * 1024) throw new ToolException("The engine output exceeds the folder limits."); }
        }
        if (requireFiles && files == 0) throw new ToolException("The local engine returned no output files.");
    }

    // Event-driven early termination is a best-effort disk budget, not a filesystem quota or sandbox.
    internal sealed class EngineOutputGuard : IDisposable
    {
        readonly CancellationTokenSource cancellation;
        readonly FileSystemWatcher watcher;
        readonly object gate = new();
        readonly string path;
        string? failure;
        bool disposed;
        public string? Failure { get { lock (gate) return failure; } }
        public CancellationToken Token => cancellation.Token;
        public EngineOutputGuard(string path, CancellationToken ct)
        {
            this.path = path; cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            watcher = new FileSystemWatcher(path) { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size, InternalBufferSize = 16384 };
            watcher.Created += Changed; watcher.Changed += Changed; watcher.Renamed += Changed;
            watcher.Error += (_, _) => Fail("The engine output changed faster than its bounded monitor could inspect.");
            watcher.EnableRaisingEvents = true;
        }
        void Changed(object sender, FileSystemEventArgs args)
        {
            lock (gate)
            {
                if (disposed || failure is not null) return;
                try { ValidateEngineFolder(path, false); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is ToolException or IOException or UnauthorizedAccessException) { Fail("The local engine exceeded its bounded output folder or returned an unreadable entry."); }
            }
        }
        void Fail(string message) { lock (gate) { if (disposed) return; failure ??= message; cancellation.Cancel(); } }
        public void Dispose() { watcher.Dispose(); lock (gate) { disposed = true; cancellation.Dispose(); } }
    }

    sealed class EngineWork : IDisposable
    {
        public string Path { get; }
        public EngineWork(string name) { Path = System.IO.Path.Combine(AppPaths.TempDir, name + "-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(Path); }
        public void Dispose() => ContextObjects.DeleteContextStaging(Path);
    }
}
