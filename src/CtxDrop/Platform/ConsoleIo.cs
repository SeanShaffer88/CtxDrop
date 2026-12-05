using System.Runtime.InteropServices;
using System.Text;

namespace CtxDrop.Platform;

/// <summary>
/// CtxDrop is a GUI-subsystem exe, so a terminal doesn't give it a console. Redirected handles (pipes and
/// files, which is how scripts and AI agents call it) work as-is; for an interactive terminal we attach to
/// the parent's console so the output is visible.
/// </summary>
internal static class ConsoleIo
{
    const int AttachParentProcess = -1, StdOutput = -11, StdError = -12;

    [DllImport("kernel32.dll")] static extern bool AttachConsole(int processId);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int handle);
    [DllImport("kernel32.dll")] static extern int GetFileType(IntPtr handle);

    static bool Usable(int std)
    {
        var h = GetStdHandle(std);
        return h != IntPtr.Zero && h != new IntPtr(-1) && GetFileType(h) != 0;
    }

    public static void Attach(out TextWriter stdout, out TextWriter stderr)
    {
        bool outOk = Usable(StdOutput), errOk = Usable(StdError);
        if (!outOk || !errOk)
        {
            AttachConsole(AttachParentProcess);
            if (!outOk) Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            if (!errOk) Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        }
        // Pipes and files get UTF-8 so non-ASCII file names survive; a real console keeps its own encoding.
        stdout = outOk ? new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true } : Console.Out;
        stderr = errOk ? new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true } : Console.Error;
    }
}
