using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace VirtualMixedDpi;

internal static class Program
{
    [DllImport("user32.dll")]
    private static extern nint GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AreDpiAwarenessContextsEqual(nint first, nint second);
    [STAThread]
    private static int Main(string[] args)
    {
        if (!(args.Length == 0 || args.Length == 1 && args[0] is "--selftest" or "--calibrate" ||
              args.Length == 2 && args[0] == "--evaluate" || args.Length == 3 && args[0] == "--capture")) return 3;
        if (args.Length == 1 && args[0] == "--selftest") return FixtureTests.Run();
        if (args.Length == 2 && args[0] == "--evaluate") return Tool.Evaluate(args[1]);
        if (!Application.SetHighDpiMode(HighDpiMode.PerMonitorV2))
        {
            if (args.Length > 0) return 3;
            MessageBox.Show("Could not establish PerMonitorV2 awareness.", "Virtual mixed-DPI: Unsupported");
            return 3;
        }
        Application.EnableVisualStyles();
        if (!AreDpiAwarenessContextsEqual(GetThreadDpiAwarenessContext(), new nint(-4)))
        {
            if (args.Length > 0) return 3;
            MessageBox.Show("Native thread awareness is not PerMonitorV2.", "Virtual mixed-DPI: Unsupported");
            return 3;
        }
        if (args.Length == 3 && args[0] == "--capture") return Tool.CaptureFile(args[1], args[2]);
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", false);
        var product = bios?.GetValue("SystemProductName") as string;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || !Environment.Is64BitOperatingSystem ||
            product?.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) != true)
        {
            MessageBox.Show("Calibration requires the approved Windows 11 x64 VirtualBox guest.", "Virtual mixed-DPI: Blocked");
            return 3;
        }
        if (args.Length == 0) { Application.Run(Tool.ArmForm()); return Environment.ExitCode; }
        if (args.Length != 1 || args[0] != "--calibrate") return 3;
        var screens = Screen.AllScreens;
        if (screens.Length > 32)
        {
            MessageBox.Show("More than 32 screens: unsupported.", "Virtual mixed-DPI");
            return 3;
        }
        var lines = new List<string> { "Calibration only. No target application qualification or receipt is produced." };
        foreach (var screen in screens)
        {
            using var probe = new Form
            {
                Text = "PMv2 calibration probe", StartPosition = FormStartPosition.Manual,
                Location = new Point(screen.WorkingArea.Left + 10, screen.WorkingArea.Top + 10),
                Size = new Size(160, 100), ShowInTaskbar = false
            };
            probe.Show();
            lines.Add($"{screen.DeviceName}: {screen.Bounds}; helper window DPI {probe.DeviceDpi}");
            probe.Close();
        }
        using var result = new Form { Text = "Virtual mixed-DPI calibration (feasibility only)", Width = 780, Height = 300 };
        result.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Text = string.Join(Environment.NewLine, lines) });
        Application.Run(result);
        return 0;
    }
}
