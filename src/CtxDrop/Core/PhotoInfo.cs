using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CtxDrop.Core;

/// <summary>
/// The photo details image actions carry from the source to a JPG or TIFF result: when it was taken, the camera and
/// lens, exposure, author, copyright and caption. Left out on purpose: GPS location, maker notes and serial numbers
/// (they can identify a person or a device), the embedded thumbnail (it would show the old picture), sizes (they
/// change), and orientation (it's already applied to the pixels, so writing it again would turn the photo twice).
/// </summary>
public static class PhotoInfo
{
    public static readonly IReadOnlySet<int> Kept = new HashSet<int>
    {
        0x010E, // ImageDescription
        0x010F, // Make
        0x0110, // Model
        0x0132, // DateTime (modified)
        0x013B, // Artist
        0x8298, // Copyright
        0x829A, // ExposureTime
        0x829D, // FNumber
        0x8822, // ExposureProgram
        0x8827, // ISO
        0x9003, // DateTimeOriginal (taken)
        0x9004, // DateTimeDigitized
        0x9010, 0x9011, 0x9012, // OffsetTime, OffsetTimeOriginal, OffsetTimeDigitized (time zone)
        0x9204, // ExposureBias
        0x9207, // MeteringMode
        0x9209, // Flash
        0x920A, // FocalLength
        0x9290, 0x9291, 0x9292, // SubSecTime*
        0xA402, // ExposureMode
        0xA403, // WhiteBalance
        0xA405, // FocalLengthIn35mmFilm
        0xA406, // SceneCaptureType
        0xA433, // LensMake
        0xA434, // LensModel
    };

    /// <summary>The kept details of an image file, from its header (the pixels aren't decoded). Empty when there are none or it can't be read.</summary>
    public static IReadOnlyList<PropertyItem> Read(string path, string? ffmpegPath = null)
    {
        IReadOnlyList<PropertyItem> gdi = [];
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var img = Image.FromStream(fs, useEmbeddedColorManagement: false, validateImageData: false);
            gdi = [.. img.PropertyItems.Where(p => Kept.Contains(p.Id))];
        }
        catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException or ExternalException or IOException or UnauthorizedAccessException)
        {
            // HEIC/AVIF aren't decoded by GDI+ on every Windows installation.
        }
        if (ffmpegPath is null || Path.GetExtension(path).ToLowerInvariant() is not (".heic" or ".heif" or ".avif"))
            return gdi;
        var probe = ReadWithFfprobe(path, ffmpegPath);
        return gdi.Concat(probe).DistinctBy(p => p.Id).ToList();
    }

    static IReadOnlyList<PropertyItem> ReadWithFfprobe(string path, string ffmpegPath)
    {
        try
        {
            var probe = Path.Combine(Path.GetDirectoryName(ffmpegPath) ?? "", "ffprobe.exe");
            if (!File.Exists(probe)) probe = ExeResolver.FromPath("ffprobe.exe") ?? "";
            if (probe.Length == 0) return [];
            var psi = new ProcessStartInfo(probe)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(probe)!,
            };
            psi.ArgumentList.Add("-v"); psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-show_entries");
            const string keys = "make,model,camera_make,camera_model,com.apple.quicktime.make,com.apple.quicktime.model,creation_time,date_time_original,date_time,com.apple.quicktime.creationdate,date,artist,comment,description,copyright,lens_model";
            psi.ArgumentList.Add($"format_tags={keys}:stream_tags={keys}");
            psi.ArgumentList.Add("-of"); psi.ArgumentList.Add("json");
            psi.ArgumentList.Add(path);
            using var process = Process.Start(psi);
            if (process is null) return [];
            var stdout = ReadLimitedAsync(process.StandardOutput, 64 * 1024);
            var stderr = DrainAsync(process.StandardError);
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                process.WaitForExit();
                Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
                return [];
            }
            Task.WhenAll(stdout, stderr).GetAwaiter().GetResult();
            var json = stdout.GetAwaiter().GetResult();
            return process.ExitCode == 0 && json is not null ? ParseProbeJson(json) : [];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    static async Task<string?> ReadLimitedAsync(StreamReader reader, int maxChars)
    {
        var output = new System.Text.StringBuilder(Math.Min(maxChars, 4096));
        var buffer = new char[4096];
        bool tooLarge = false;
        int n;
        while ((n = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            int keep = Math.Min(n, maxChars - output.Length);
            if (keep > 0) output.Append(buffer, 0, keep);
            if (keep < n) tooLarge = true;
        }
        return tooLarge ? null : output.ToString();
    }

    static async Task DrainAsync(StreamReader reader)
    {
        var buffer = new char[2048];
        while (await reader.ReadAsync(buffer).ConfigureAwait(false) > 0) { }
    }

    internal static IReadOnlyList<PropertyItem> ParseProbeJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void ReadTags(JsonElement node)
        {
            if (node.ValueKind != JsonValueKind.Object) return;
            if (node.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object)
                foreach (var tag in tags.EnumerateObject())
                    if (tag.Value.ValueKind == JsonValueKind.String) values[tag.Name] = tag.Value.GetString() ?? "";
        }
        ReadTags(doc.RootElement);
        if (doc.RootElement.TryGetProperty("format", out var format)) ReadTags(format);
        if (doc.RootElement.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
            foreach (var stream in streams.EnumerateArray()) ReadTags(stream);

        var result = new List<PropertyItem>();
        foreach (var (name, id) in new[]
        {
            ("make", 0x010F), ("camera_make", 0x010F), ("com.apple.quicktime.make", 0x010F),
            ("model", 0x0110), ("camera_model", 0x0110), ("com.apple.quicktime.model", 0x0110),
            ("description", 0x010E), ("comment", 0x010E), ("artist", 0x013B),
            ("copyright", 0x8298), ("lens_model", 0xA434),
        })
            if (values.TryGetValue(name, out var text) && !result.Any(p => p.Id == id)) AddAscii(result, id, text);

        foreach (var key in new[] { "date_time_original", "creation_time", "com.apple.quicktime.creationdate", "date_time", "date" })
            if (values.TryGetValue(key, out var date) && ToExifDate(date) is { } exif)
            {
                AddAscii(result, key == "date_time" ? 0x0132 : 0x9003, exif);
                break;
            }
        return result;
    }

    static void AddAscii(List<PropertyItem> items, int id, string text)
    {
        text = new string(text.Where(c => !char.IsControl(c)).Take(512).ToArray()).Trim();
        if (text.Length == 0) return;
        var value = (PropertyItem)RuntimeHelpers.GetUninitializedObject(typeof(PropertyItem));
        value.Id = id;
        value.Type = 2;
        value.Value = System.Text.Encoding.ASCII.GetBytes(text + "\0");
        value.Len = value.Value.Length;
        items.Add(value);
    }

    static string? ToExifDate(string value)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            return date.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
        return value.Length >= 19 && value[4] == ':' && value[7] == ':' ? value[..19] : null;
    }

    /// <summary>Puts the details on an image about to be saved; the JPEG and TIFF encoders write them out.</summary>
    public static void Apply(Image img, IReadOnlyList<PropertyItem>? items)
    {
        if (items is null) return;
        foreach (var p in items)
        {
            try { img.SetPropertyItem(p); }
            catch (Exception ex) when (ex is ArgumentException or ExternalException) { } // one odd tag mustn't fail the save
        }
    }
}
