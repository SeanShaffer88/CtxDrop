using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CtxDrop.Core;
using CtxDrop.Domain;
using CtxDrop.BackgroundRemoval.Managed;


namespace CtxDrop.BackgroundRemoval;

/// <summary>Optional out-of-process CPU module. It never obtains models or connects to a service.</summary>
public static class Program
{
    const int Side = 320;
    const long MaxPixels = 20_000_000, MaxModelBytes = 16L * 1024 * 1024;

    public static Task<int> Main(string[] args)=>RunAsync(args,CancellationToken.None);
    internal static async Task<int> RunAsync(string[] args,CancellationToken cancellationToken)
    {
        string? staging = null;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(TimeSpan.FromMinutes(10));
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            var values = Parse(args);
            string Require(string key) => values.TryGetValue(key, out var value) && value.Length > 0 ? value : throw new ArgumentException("Missing " + key);
            var source = Require("--input"); var output = Require("--output"); var model = Require("--model"); var expectedHash = Require("--model-sha256");
            if (!Path.IsPathFullyQualified(source) || !Path.IsPathFullyQualified(output) || !Path.IsPathFullyQualified(model)) throw new ArgumentException("Input, output and model paths must be absolute.");
            source = Path.GetFullPath(source); output = Path.GetFullPath(output); model = Path.GetFullPath(model);
            if (!File.Exists(source) || !File.Exists(model) || File.Exists(output) || !Directory.Exists(Path.GetDirectoryName(output)))
                throw new ArgumentException("Input and model must exist. Output must be new in an existing folder.");
            if (expectedHash.Length != 64 || expectedHash.Any(c => !Uri.IsHexDigit(c))) throw new ArgumentException("Supply a full model SHA-256.");
            var info = new FileInfo(model);
            if (info.Length is < 1 or > MaxModelBytes) throw new ArgumentException("The ONNX model exceeds the 16 MiB supported-profile limit.");
            string ffmpeg = values.GetValueOrDefault("--ffmpeg") ?? FindOnPath(OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg")
                ?? throw new ArgumentException("FFmpeg is required. Supply --ffmpeg with its absolute path.");
            if (!Path.IsPathFullyQualified(ffmpeg) || !File.Exists(ffmpeg)) throw new ArgumentException("FFmpeg must name an existing absolute executable path.");
            string probe = Path.Combine(Path.GetDirectoryName(ffmpeg)!, OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");
            if (!File.Exists(probe)) throw new ArgumentException("ffprobe must be beside the selected FFmpeg.");
            var dimensions = await Dimensions(probe, source, stop.Token);
            if ((long)dimensions.Width * dimensions.Height > MaxPixels) throw new ArgumentException("The image exceeds 20 million pixels.");
            string root = values.GetValueOrDefault("--work-dir") ?? Path.GetDirectoryName(output)!;
            if (!Path.IsPathFullyQualified(root) || !Directory.Exists(root)) throw new ArgumentException("The work directory must be an existing absolute folder.");
            staging = Path.Combine(root, "background-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
            var frozenModel = Path.Combine(staging, "model.onnx");
            await using (var inputModel = new FileStream(model, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
            await using (var outputModel = new FileStream(frozenModel, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536]; long copied = 0; int read;
                while ((read = await inputModel.ReadAsync(buffer, stop.Token)) > 0)
                {
                    copied += read; if (copied > MaxModelBytes) throw new ArgumentException("The model grew beyond the byte limit.");
                    await outputModel.WriteAsync(buffer.AsMemory(0, read), stop.Token);
                }
            }
            await using (var bytes = File.OpenRead(frozenModel))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(bytes, stop.Token));
                if (!actual.Equals(expectedHash, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The local model SHA-256 does not match.");
            }
            var rgb = Path.Combine(staging, "input.rgb"); var maskPath = Path.Combine(staging, "mask.pgm"); var rendered = Path.Combine(staging, "output.png");
            await Run(ffmpeg, ["-v", "error", "-nostdin", "-i", source, "-vf", "scale=320:320", "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", rgb], stop.Token);
            if (new FileInfo(rgb).Length != Side * Side * 3) throw new ToolException("FFmpeg did not produce the required RGB tensor.");
            var pixels = await File.ReadAllBytesAsync(rgb, stop.Token);
            var alpha = Infer(frozenModel, pixels, stop.Token,expectedHash);
            await using (var mask = new FileStream(maskPath, FileMode.CreateNew, FileAccess.Write))
            {
                await mask.WriteAsync(Encoding.ASCII.GetBytes("P5\n320 320\n255\n"), stop.Token); await mask.WriteAsync(alpha, stop.Token);
            }
            await Run(ffmpeg, ["-v", "error", "-nostdin", "-i", source, "-i", maskPath, "-filter_complex", "[1:v][0:v]scale2ref[alpha][base];[base][alpha]alphamerge[out]", "-map", "[out]", "-frames:v", "1", rendered], stop.Token);
            if (new FileInfo(rendered).Length > 128L * 1024 * 1024) throw new ToolException("The rendered PNG exceeds 128 MiB.");
            var finalDimensions = await Dimensions(probe, rendered, stop.Token);
            CommitOutput(rendered,output,stop.Token);
            Console.WriteLine(JsonSerializer.Serialize(new { ok = true, schema = "ctxdrop.background-removal/1", width = finalDimensions.Width, height = finalDimensions.Height }));
            return 0;
        }
        catch (ArgumentException ex) { Console.WriteLine(JsonSerializer.Serialize(new { ok = false, code = "bad_arguments", message = ex.Message })); return 2; }
        catch (OperationCanceledException) { Console.WriteLine("{\"ok\":false,\"code\":\"canceled\"}"); return 1; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException  or ToolException or InvalidDataException or JsonException
            or InvalidOperationException or KeyNotFoundException or OverflowException or DllNotFoundException or TypeInitializationException or BadImageFormatException)
        { Console.WriteLine("{\"ok\":false,\"code\":\"failed\",\"message\":\"The local background removal operation failed. Check the model and FFmpeg contract.\"}"); return 1; }
        finally
        {
            Console.CancelKeyPress -= cancel;
            if (staging is not null) try { Directory.Delete(staging, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine("Owned background staging cleanup failed."); }
        }
    }

    internal static void CommitOutput(string rendered,string output,CancellationToken cancellationToken)
    {cancellationToken.ThrowIfCancellationRequested();File.Move(rendered,output,overwrite:false);}

    /// <summary>U2-Net RGB 320x320 preprocessing and a normalized first-output alpha mask. No custom operators are registered.</summary>
    internal static byte[] Infer(string model, byte[] rgb) => Infer(model,rgb,CancellationToken.None);
    internal static byte[] Infer(string model, byte[] rgb,CancellationToken ct,string? expectedSha256=null)
    {
        var data=Preprocess(rgb,ct);
        using var session = ManagedMaskModel.Load(model, ct,expectedSha256);
        var values = session.Evaluate(data, ct);
        if (values.Any(v => !float.IsFinite(v))) throw new InvalidDataException("The model produced a nonfinite mask.");
        float min = values.Min(), max = values.Max();
        if (!float.IsFinite(max - min) || max - min < 1e-6) throw new InvalidDataException("The model produced an invalid or constant mask; no image was committed.");
        return values.Select(v => (byte)Math.Clamp((int)Math.Round((v - min) / (max - min) * 255), 0, 255)).ToArray();
    }
    internal static float[] Preprocess(byte[] rgb,CancellationToken ct=default)
    {
        if (rgb.Length != Side * Side * 3) throw new ArgumentException("A 320 by 320 RGB tensor is required.");
        var data = new float[Side * Side * 3];
        float maximum = Math.Max(1, rgb.Max(b => (int)b));
        float[] mean = [.485f, .456f, .406f], deviation = [.229f, .224f, .225f];
        for (int i = 0; i < Side * Side; i++)
        {if((i&16383)==0)ct.ThrowIfCancellationRequested();for (int c = 0; c < 3; c++) data[c * Side * Side + i] = (rgb[i * 3 + c] / maximum - mean[c]) / deviation[c];}
        return data;
    }

    static async Task Run(string exe, string[] args, CancellationToken ct)
    {
        var bounded = new List<string>();
        foreach (string argument in args) { if (argument == "-i") bounded.AddRange(["-protocol_whitelist", "file,pipe"]); bounded.Add(argument); }
        var result = await ProcessRunner.RunAsync(exe, bounded, null, null, TimeSpan.FromSeconds(30), ct, limits: new(TimeSpan.FromMinutes(3), 1024 * 1024, 64 * 1024));
        if (result.ExitCode != 0) throw new ToolException("The selected FFmpeg operation failed.");
    }

    static async Task<(int Width, int Height)> Dimensions(string probe, string path, CancellationToken ct)
    {
        var text = new StringBuilder();
        var result = await ProcessRunner.RunAsync(probe, ["-v", "error", "-protocol_whitelist", "file,pipe", "-select_streams", "v:0", "-show_entries", "stream=width,height", "-of", "json", path],
            line => text.AppendLine(line), null, TimeSpan.FromSeconds(10), ct, limits: new(TimeSpan.FromSeconds(15), 64 * 1024));
        if (result.ExitCode != 0) throw new ToolException("ffprobe could not inspect the image.");
        using var json = JsonDocument.Parse(text.ToString());
        var stream = json.RootElement.GetProperty("streams").EnumerateArray().First();
        int width = stream.GetProperty("width").GetInt32(), height = stream.GetProperty("height").GetInt32();
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) throw new InvalidDataException("The image exceeds the pixel limit.");
        return (width, height);
    }

    static Dictionary<string, string> Parse(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] allowed = ["--input", "--output", "--model", "--model-sha256", "--ffmpeg", "--work-dir"];
        for (int i = 0; i < args.Length; i += 2)
        { if (!allowed.Contains(args[i], StringComparer.Ordinal) || i + 1 >= args.Length || !result.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Use each supported option once with a value."); }
        return result;
    }

    static string? FindOnPath(string name) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(p => Path.IsPathFullyQualified(p)).Select(p => Path.Combine(p, name)).FirstOrDefault(File.Exists);
}
