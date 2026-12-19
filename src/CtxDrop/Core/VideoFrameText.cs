using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CtxDrop.Core;

/// <summary>Single-frame OCR for fixed local MP4s. No playlist, search across frames, or network input.</summary>
internal static class VideoFrameText
{
    internal const string ActionId = "video.frame.ocr";
    internal const string TimestampKey = "frame_ocr_seconds";
    internal const string Suffix = "_frame_text";
    internal const long MaxBytes = 256L * 1024 * 1024;
    internal const int MaxSeconds = 3600;
    const int MaxPngBytes = 16 * 1024 * 1024;
    static readonly string[] Brands = ["isom", "iso2", "iso4", "iso5", "iso6", "mp41", "mp42", "avc1", "M4V ", "dash", "MSNV"];

    internal static bool Accepts(InputItem item) =>
        OperatingSystem.IsWindows() && item.Readable && !item.CloudOnly &&
        item.Kind == FileKind.Video && item.Format == "mp4" && item.Size is > 0 and <= MaxBytes;

    internal static bool TryTimestamp(string raw, out decimal seconds)
    {
        // Deliberately invariant: no exponent, sign, colon, or thousands separator.
        seconds = 0;
        if (raw.Any(c => c != '.' && !char.IsAsciiDigit(c))) return false;
        var dot = raw.IndexOf('.');
        return raw.Length is > 0 and <= 8 && raw[0] != '.' && raw[^1] != '.' &&
            (dot < 0 || raw.Length - dot - 1 <= 3) &&
            decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds) &&
            seconds is >= 0 and <= MaxSeconds;
    }

    internal static bool IsMp4Header(ReadOnlySpan<byte> header, long length)
    {
        if (header.Length < 16 || !header[4..8].SequenceEqual("ftyp"u8))
            return false;
        uint box = BinaryPrimitives.ReadUInt32BigEndian(header);
        return box >= 16 && box <= length &&
            Array.IndexOf(Brands, Encoding.ASCII.GetString(header[8..12])) >= 0;
    }

    internal static async Task<string> ReadAsync(string input, string timestamp, string ffmpeg, string tesseract, CancellationToken ct)
    {
        if (!TryTimestamp(timestamp, out decimal seconds))
            throw new ToolException("Enter a timestamp from 0 to 3600 seconds with up to three decimal places, using a period (for example, 12.5).");
        if (!OperatingSystem.IsWindows() || !string.Equals(Path.GetExtension(input), ".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ToolException("Frame OCR needs an MP4 on a fixed local Windows NTFS drive.");

        input = Path.GetFullPath(input);
        WindowsRestoreHandle pin;
        try { pin = WindowsRestoreHandle.Open(input, forRemoval: false, requireLocalContent: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { throw new ToolException("Frame OCR cannot read this file safely. Use an ordinary MP4 on a fixed local NTFS drive."); }
        using (pin)
        {
            if (pin.ReadableLength is < 16 or > MaxBytes)
                throw new ToolException("Frame OCR accepts MP4 files up to 256 MiB.");
            byte[] header = new byte[16];
            pin.ReadAt(0, header);
            if (!IsMp4Header(header, pin.ReadableLength))
                throw new ToolException("This file does not have a supported MP4 header.");

            ct.ThrowIfCancellationRequested();
            string scratch = Path.Combine(AppPaths.TempDir, "frame-text-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                string png = Path.Combine(scratch, "frame.png");
                // No inferred demuxer, external data references, network or pipe. Use output seeking,
                // which discards earlier decoded frames and keeps the first at or after the requested time.
                var extraction = await ProcessRunner.RunAsync(ffmpeg,
                    ["-hide_banner", "-loglevel", "error", "-nostdin", "-n", "-xerror",
                    "-max_alloc", "67108864", "-filter_threads", "1", "-protocol_whitelist", "file", "-f", "mov",
                    "-enable_drefs", "0", "-use_absolute_path", "0", "-max_pixels", "8294400", "-threads", "1",
                    "-i", input, "-ss", seconds.ToString(CultureInfo.InvariantCulture), "-map", "0:V:0", "-an", "-sn", "-dn",
                    "-vf", "scale=w='min(1600,iw)':h='min(1600,ih)':force_original_aspect_ratio=decrease",
                    "-frames:v", "1", "-threads", "1", "-f", "image2", "-update", "1", png],
                    null, null, null, ct, scratch, new(TimeSpan.FromSeconds(45), 32768, 8192)).ConfigureAwait(false);
                if (extraction.ExitCode != 0)
                    throw new ToolException("FFmpeg could not decode a frame within the supported size and time limits.");
                if (!File.Exists(png) || new FileInfo(png).Length is < 1 or > MaxPngBytes)
                    throw new ToolException("There is no supported video frame at or after that timestamp.");

                var text = new StringBuilder();
                var ocr = await ProcessRunner.RunAsync(tesseract,
                    [png, "stdout", "-l", "eng", "--psm", "11"], line => text.AppendLine(line), null, null,
                    ct, scratch, new(TimeSpan.FromSeconds(30), 262144, 8192)).ConfigureAwait(false);
                if (ocr.ExitCode != 0)
                    throw new ToolException("Tesseract could not read the frame. Check that its English language data is installed.");
                string result = text.ToString().Trim();
                if (result.Length == 0)
                    throw new ToolException("Tesseract did not detect text in this frame.");
                return result + "\n";
            }
            finally
            {
                try { File.Delete(Path.Combine(scratch, "frame.png")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { Directory.Delete(scratch); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
