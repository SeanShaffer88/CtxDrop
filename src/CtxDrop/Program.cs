using CtxDrop.UI;

namespace CtxDrop;

internal static class Program
{
    static int _crashLogOpened;

    [STAThread]
    static int Main(string[] args)
    {
        if (Cli.IsCommand(args) && !Cli.IsGuiFfmpegInstall(args)) return RunCli(args);

        var (startSettings, _) = SettingsStore.Load();
        Loc.Apply(startSettings.Language);
        Theme.Apply(startSettings.Theme);
        Theme.SetAccentOverride(startSettings.Accent);
        if (Cli.IsGuiFfmpegInstall(args)) return RunFfmpegSetup(args);

        using var broker = new InstanceBroker();
        if (broker.TryForward(args)) return 0; // the running instance took over

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        MenuTypography.CaptureGdiSystemDpi();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Unobserved task exception", e.Exception); e.SetObserved(); };

        using var host = new AppHost();
        host.Open(args);
        if (broker.IsPrimary)
        {
            broker.StartServer(host.OpenFromRemote);
            _ = Task.Run(() =>
            {
                try { TempSweeper.Sweep(DateTime.UtcNow); }
                catch (Exception ex) { Log.Error("Removing leftover temporary files failed", ex); }
            });
        }
        Application.Run(host);
        return 0;
    }

    /// <summary>Command mode: no window, no single-instance handoff; output to the caller's stdout/stderr.</summary>
    static int RunCli(string[] args)
    {
        ConsoleIo.Attach(out var stdout, out var stderr);
        if (!Cli.UsesRestrictedStartup(args))
        {
            var (settings, _) = Cli.LoadCommandSettings(args);
            Loc.Apply(settings.Language);
        }
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        try { return Cli.RunAsync(args, stdout, stderr, cts.Token).GetAwaiter().GetResult(); }
        finally { stdout.Flush(); stderr.Flush(); }
    }

    /// <summary>"ffmpeg install --gui [--language xx]": the download dialog on its own, for installers and shortcuts.</summary>
    static int RunFfmpegSetup(string[] args)
    {
        int li = Array.FindIndex(args, a => a.Equals("--language", StringComparison.OrdinalIgnoreCase));
        if (li >= 0 && li + 1 < args.Length && Loc.Normalize(args[li + 1]) is { } code) Loc.Apply(code);

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var (settings, _) = SettingsStore.Load();
        if (FfmpegLocator.Find(settings) is { } ff && FfmpegLocator.FindProbe(settings, ff) != null) return 0;
        using var owner = new Form { ShowInTaskbar = true, Text = "CtxDrop", Icon = Theme.AppIcon, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1), Opacity = 0 };
        owner.Show();
        var path = FfmpegSetup.Download(owner);
        return path is null ? 1 : 0;
    }

    static void Report(Exception ex)
    {
        Log.Error("UI exception", ex);
        MessageBox.Show(Loc.F("error.crash", "CtxDrop has a problem:\n\n{0}\n\nCtxDrop wrote the details to {1}", SecretRedactor.Redact(ex.Message), AppPaths.LogFile),
            "CtxDrop", MessageBoxButtons.OK, MessageBoxIcon.Error);
        OpenCrashLogOnce();
    }

    static void OpenCrashLogOnce()
    {
        bool isCi = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CI"))
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
        if (!Environment.UserInteractive || isCi || Interlocked.Exchange(ref _crashLogOpened, 1) != 0) return;
        try { ShellOps.OpenInNotepad(AppPaths.LogFile); }
        catch (Exception ex) { Log.Error("Opening the crash log failed", ex); }
    }
}
