using System.Text;

namespace CtxDrop.Tests;

public class DetectorTests
{
    static byte[] B(params int[] v) => v.Select(x => (byte)x).ToArray();
    static byte[] A(string s) => Encoding.ASCII.GetBytes(s);
    static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public static TheoryData<byte[], string, FileKind, string> Signatures => new()
    {
        { B(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0), ".png", FileKind.Image, "png" },
        { B(0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10), ".jpg", FileKind.Image, "jpeg" },
        { A("GIF89a......"), ".gif", FileKind.Image, "gif" },
        { Cat(A("RIFF"), B(0, 0, 0, 0), A("WEBPVP8 ")), ".webp", FileKind.Image, "webp" },
        { Cat(A("RIFF"), B(0, 0, 0, 0), A("WAVEfmt ")), ".wav", FileKind.Audio, "wav" },
        { Cat(A("RIFF"), B(0, 0, 0, 0), A("AVI LIST")), ".avi", FileKind.Video, "avi" },
        { Cat(B(0, 0, 0, 0x20), A("ftypisom"), B(0, 0, 0, 0)), ".mp4", FileKind.Video, "mp4" },
        { Cat(B(0, 0, 0, 0x14), A("ftypqt  "), B(0, 0, 0, 0)), ".mov", FileKind.Video, "mov" },
        { Cat(B(0, 0, 0, 0x20), A("ftypM4A "), B(0, 0, 0, 0)), ".m4a", FileKind.Audio, "m4a" },
        { Cat(B(0, 0, 0, 0x18), A("ftypheic"), B(0, 0, 0, 0)), ".heic", FileKind.Image, "heic" },
        { Cat(B(0, 0, 0, 0x1C), A("ftypavif"), B(0, 0, 0, 0)), ".avif", FileKind.Image, "avif" },
        { Cat(B(0, 0, 0, 0x1C), A("ftypmif1"), B(0, 0, 0, 0), A("mif1avif")), ".avif", FileKind.Image, "avif" },
        { Cat(B(0x1A, 0x45, 0xDF, 0xA3), A("....webm")), ".webm", FileKind.Video, "webm" },
        { Cat(B(0x1A, 0x45, 0xDF, 0xA3), A("matroska")), ".mkv", FileKind.Video, "mkv" },
        { A("OggS\0\x02......"), ".ogg", FileKind.Audio, "ogg" },
        { A("fLaC...."), ".flac", FileKind.Audio, "flac" },
        { A("ID3\x04\0"), ".mp3", FileKind.Audio, "mp3" },
        { B(0x50, 0x4B, 0x03, 0x04, 0x14, 0), ".zip", FileKind.Archive, "zip" },
        { B(0x50, 0x4B, 0x03, 0x04, 0x14, 0), ".docx", FileKind.Document, "word" },
        { B(0x50, 0x4B, 0x03, 0x04, 0x14, 0), ".epub", FileKind.Other, "zipdoc" },
        { B(0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1), ".xls", FileKind.Document, "sheet" },
        { B(0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1), ".msi", FileKind.Other, "ole" },
        { A(@"{\rtf1\ansi"), ".rtf", FileKind.Document, "word" },
        { B(0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C), ".7z", FileKind.Archive, "7z" },
        { A("%PDF-1.7"), ".pdf", FileKind.Document, "pdf" },
        { A("MZ\x90\0"), ".exe", FileKind.Other, "exe" },
        { B(0xFF, 0xF1, 0x50, 0x80), ".aac", FileKind.Audio, "aac" },
    };

    [Theory, MemberData(nameof(Signatures))]
    public void Sniff_RecognizesSignatures(byte[] header, string ext, FileKind kind, string format)
    {
        Assert.Equal((kind, format), Detector.Sniff(header, ext));
    }

    [Fact]
    public void Content_BeatsExtension_AndLeavesANote()
    {
        using var d = new TestDir();
        var jpegNamedPng = d.File("photo.png", B(0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46));
        var item = Make.Item(jpegNamedPng, d.Path);
        Assert.Equal(FileKind.Image, item.Kind);
        Assert.Equal("jpeg", item.Format);
        Assert.Contains("JPEG", item.Note);
    }

    [Fact]
    public void ExtensionlessMedia_IsFoundBySignature()
    {
        using var d = new TestDir();
        var p = d.File("download", Cat(B(0, 0, 0, 0x20), A("ftypisom"), new byte[40]));
        Assert.Equal(FileKind.Video, Make.Item(p, d.Path).Kind);
    }

    [Fact]
    public void UnknownBinary_IsOther_UnknownText_IsText()
    {
        using var d = new TestDir();
        Assert.Equal(FileKind.Other, Make.Item(d.File("blob.xyz", B(0, 1, 2, 3, 0, 0, 9, 200)), d.Path).Kind);
        Assert.Equal(FileKind.Text, Make.Item(d.File("README", "plain words here\nmore"), d.Path).Kind);
    }

    [Fact]
    public void ZeroByteFile_IsNoted_AndNotProcessable()
    {
        using var d = new TestDir();
        var item = Make.Item(d.File("empty.mp4", []), d.Path);
        Assert.Equal(FileKind.Video, item.Kind); // by extension
        Assert.Equal("Empty file", item.Note);
        var actions = ActionRegistry.Create(Make.Settings());
        Assert.DoesNotContain(actions, a => a.Section == Sections.Video && a.Accepts(item));
    }

    [Fact]
    public void LockedFile_IsMarkedUnreadable()
    {
        using var d = new TestDir();
        var p = d.File("locked.txt", "data");
        using var hold = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var item = Make.Item(p, d.Path);
        Assert.False(item.Readable);
        Assert.Equal(FileKind.Text, item.Kind);
    }

    [Fact]
    public void Gif_AnimationIsDetected()
    {
        Assert.False(Detector.GifIsAnimated(new MemoryStream(Gif(frames: 1))));
        Assert.True(Detector.GifIsAnimated(new MemoryStream(Gif(frames: 3))));
    }

    /// <summary>Minimal valid GIF with N 1×1 frames.</summary>
    internal static byte[] Gif(int frames)
    {
        var ms = new MemoryStream();
        ms.Write(A("GIF89a"));
        ms.Write(B(1, 0, 1, 0, 0x80, 0, 0));            // 1×1, global color table (2 colors)
        ms.Write(B(0, 0, 0, 255, 255, 255));
        for (int i = 0; i < frames; i++)
        {
            ms.Write(B(0x21, 0xF9, 4, 0, 10, 0, 0, 0));   // graphic control extension
            ms.Write(B(0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0)); // image descriptor
            ms.Write(B(2, 2, 0x4C, 0x01, 0));             // LZW data
        }
        ms.WriteByte(0x3B);
        return ms.ToArray();
    }
}
