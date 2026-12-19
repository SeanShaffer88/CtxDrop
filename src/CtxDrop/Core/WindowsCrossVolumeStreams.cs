using Microsoft.Win32.SafeHandles;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Core;

/// <summary>A bounded, handle-based gate for the cross-volume byte-copy path on Windows.</summary>
internal static class WindowsCrossVolumeStreams
{
    // Do not silently downgrade other Windows failures (access denied, sharing, path or collision)
    // to a copy/delete operation.
    internal static bool IsCrossDeviceRename(IOException error) =>
        error.InnerException is Win32Exception { NativeErrorCode: 17 }; // ERROR_NOT_SAME_DEVICE

    internal static void RequireOnlyDefaultDataStream(SafeFileHandle source)
    {
        if (!OperatingSystem.IsWindows()) return;
        // FILE_STREAM_INFO starts with a 24-byte fixed header, then a UTF-16 stream name.
        // A small result buffer is sufficient for the single permitted stream. Fail closed
        // if the file system cannot enumerate the streams or needs a larger buffer.
        byte[] info = new byte[512];
        if (!GetFileInformationByHandleEx(source, 7 /* FileStreamInfo */, info, (uint)info.Length))
            throw new IOException("CtxDrop could not verify the source file streams. The source was retained.");
        if (BinaryPrimitives.ReadUInt32LittleEndian(info) != 0
            || BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(4)) != 14
            || !info.AsSpan(24, 14).SequenceEqual(Encoding.Unicode.GetBytes("::$DATA")))
            throw new IOException("This file has extra data streams that a cross-volume Move cannot preserve. The source was retained.");
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, [Out] byte[] information, uint length);
}
