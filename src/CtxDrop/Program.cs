using CtxDrop.UI;

namespace CtxDrop;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        using var broker = new InstanceBroker();
        if (broker.TryForward(args)) return 0; // the running instance took over

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Unobserved task exception", e.Exception); e.SetObserved(); };

        using var host = new AppHost();
        host.Open(args);
        if (broker.IsPrimary) broker.StartServer(host.OpenFromRemote);
        Application.Run(host);
        return 0;
    }

    static void Report(Exception ex)
    {
        Log.Error("UI exception", ex);
        MessageBox.Show($"Something went wrong:\n\n{ex.Message}\n\nDetails were written to {AppPaths.LogFile}",
            "CtxDrop", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
