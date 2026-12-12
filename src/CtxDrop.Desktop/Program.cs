using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using CtxDrop.Core;
namespace CtxDrop.Desktop;
internal static class Program
{
    public static string[] InitialPaths=[];
    public static DesktopInstance? Instance;
    [STAThread]
    public static int Main(string[] args)
    {
        if(args is ["--install-desktop-entry"] or ["--remove-desktop-entry"])
        {
            if(!OperatingSystem.IsLinux()){Console.Error.WriteLine("Desktop entry integration is available on Linux.");return 2;}
            try
            {
                string executable=Environment.ProcessPath??throw new IOException("The executable path is unavailable.");
                if(Path.GetFileNameWithoutExtension(executable)=="dotnet")throw new IOException("Publish the desktop host before installing desktop integration.");
                if(args[0]=="--install-desktop-entry")Console.WriteLine("Installed: "+LinuxDesktopIntegration.Install(executable,LinuxDesktopIntegration.ApplicationsDirectory()));
                else Console.WriteLine(LinuxDesktopIntegration.Remove(executable,LinuxDesktopIntegration.ApplicationsDirectory())?"Desktop entry removed.":"No matching desktop entry exists.");
                return 0;
            }
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){Console.Error.WriteLine(e.Message);return 1;}
        }
        if(Cli.IsCommand(args)) return Cli.RunAsync(args,Console.Out,Console.Error).GetAwaiter().GetResult();
        using var instance=new DesktopInstance();Instance=instance;
        if(!instance.IsPrimary)
        {
            try {instance.ForwardAsync(args,CancellationToken.None).GetAwaiter().GetResult();return 0;}
            catch(Exception e) when(e is IOException or TimeoutException or ArgumentException) {Console.Error.WriteLine(e.Message);return 1;}
        }
        InitialPaths=args;
        return BuildApp().StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildApp()=>AppBuilder.Configure<DesktopApp>().UsePlatformDetect().LogToTrace();
}
public sealed class DesktopApp : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        var (settings,_)=SettingsStore.Load();
        Loc.Apply(settings.Language);
        DesktopAppearance.Apply(this,settings);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window=new MainWindow(); desktop.MainWindow=window;
            Program.Instance!.Start(paths=>Avalonia.Threading.Dispatcher.UIThread.Post(()=>window.Receive(paths)));
            window.Receive(Program.InitialPaths);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
