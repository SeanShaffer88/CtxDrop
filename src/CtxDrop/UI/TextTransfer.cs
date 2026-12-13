using System.Buffers.Binary;
using System.Text;

namespace CtxDrop.UI;

/// <summary>Reads the supported in-memory OLE formats; does not access the clipboard itself.</summary>
internal static class TextTransfer
{
    internal const string BrowserLink = "UniformResourceLocatorW";
    internal const string ExcludeFromMonitoring = "ExcludeClipboardContentFromMonitorProcessing";
    internal const string IncludeInHistory = "CanIncludeInClipboardHistory";
    internal const string UploadToCloud = "CanUploadToCloudClipboard";

    internal enum State { Unsupported, Protected, TooLarge, Ready }

    internal static bool HasText(IDataObject? data) =>
        data is ITypedDataObject && (Has(data, BrowserLink) || Has(data, DataFormats.UnicodeText) || Has(data, DataFormats.Text));

    internal static State Read(IDataObject? data, out string? text)
    {
        text = null;
        // WinForms wraps external clipboard and OLE sources in typed DataObjects.
        // Do not ask an untyped source to deserialize an arbitrary object.
        if (data is not ITypedDataObject typed || !HasText(data)) return State.Unsupported;

        // Do not re-publish text its producer marked private as an ordinary clipboard item.
        // An unexpected value in a privacy marker is not permission to ignore it.
        if (Has(data, ExcludeFromMonitoring) || Denies(typed, IncludeInHistory) || Denies(typed, UploadToCloud))
            return State.Protected;

        if (Has(data, BrowserLink) && BrowserAddress(typed) is { } url)
        {
            text = url;
            return State.Ready;
        }

        if (!typed.TryGetData<string>(DataFormats.UnicodeText, autoConvert: false, out var value))
            typed.TryGetData<string>(DataFormats.Text, autoConvert: false, out value);
        if (value is null) return State.Unsupported;
        if (value.Length > TextIntake.MaxCharacters) return State.TooLarge;
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\0')) return State.Unsupported;
        text = value;
        return State.Ready;
    }

    static bool Has(IDataObject data, string format) => data.GetDataPresent(format, autoConvert: false);

    static bool Denies(ITypedDataObject data, string format)
    {
        if (!Has(data, format)) return false;
        if (data.TryGetData<MemoryStream>(format, autoConvert: false, out var stream))
            return !stream.CanRead || stream.Length != 4 || BinaryPrimitives.ReadUInt32LittleEndian(stream.ToArray()) != 1;
        if (data.TryGetData<byte[]>(format, autoConvert: false, out var bytes))
            return bytes.Length != 4 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 1;
        if (data.TryGetData<int>(format, autoConvert: false, out var signed)) return signed != 1;
        if (data.TryGetData<uint>(format, autoConvert: false, out var unsigned)) return unsigned != 1;
        return true;
    }

    static string? BrowserAddress(ITypedDataObject data)
    {
        const int urlByteCap = 64 * 1024;
        string? text;
        byte[]? bytes = null;
        if (data.TryGetData<MemoryStream>(BrowserLink, autoConvert: false, out var stream) && stream.CanRead
            && stream.Length <= urlByteCap)
            bytes = stream.ToArray();
        else if (data.TryGetData<byte[]>(BrowserLink, autoConvert: false, out var array) && array.Length <= urlByteCap)
            bytes = array;
        if (bytes is not null)
        {
            if ((bytes.Length & 1) != 0) return null;
            try { text = new UnicodeEncoding(false, false, true).GetString(bytes); }
            catch (DecoderFallbackException) { return null; }
        }
        else if (!data.TryGetData<string>(BrowserLink, autoConvert: false, out text))
        {
            return null;
        }
        if (text.Length > urlByteCap / 2) return null;
        var candidate = text.TrimEnd('\0');
        return TextIntake.IsWebLink(candidate, out _) ? candidate : null;
    }
}
