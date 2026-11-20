using Avalonia;

namespace Jourfin.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--install-desktop"])
        {
            Console.WriteLine(Jourfin.Infrastructure.DesktopIntegration.InstallLinuxLauncher(AppContext.BaseDirectory));
            return;
        }
        if (args is ["--mcp", ..])
        {
            Console.Error.WriteLine("--mcp comes in version 0.4.");
            Environment.ExitCode = 2;
            return;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().With(new X11PlatformOptions { WmClass = "Jourfin", OverlayPopups = true }).UsePlatformDetect().LogToTrace();
}
