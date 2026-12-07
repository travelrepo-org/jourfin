using Avalonia;

namespace Jourfin.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Run by the install scripts and the Windows installer: the launcher file Jourfold looks for on every system
        // (docs/jourfold-integration.md §1), and with --install-desktop on Linux the menu entry, file type and
        // jourfin:// scheme. The app writes the launcher file again at every start.
        if (args is ["--install-desktop"] or ["--write-launcher"])
        {
            Jourfin.Infrastructure.LauncherFile.Write(Jourfin.Infrastructure.LocalStore.DataHome(), Jourfin.Infrastructure.LauncherFile.ThisExecutable(), Jourfin.Application.AppInfo.Version);
            if (args[0] == "--install-desktop" && OperatingSystem.IsLinux()) Console.WriteLine(Jourfin.Infrastructure.DesktopIntegration.InstallLinuxLauncher(AppContext.BaseDirectory));
            return;
        }
        if (args is ["--mcp", ..])
        {
            Environment.ExitCode = Jourfin.Infrastructure.McpLauncher.RunAsync(args[1..]).GetAwaiter().GetResult();
            return;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().With(new X11PlatformOptions { WmClass = "Jourfin", OverlayPopups = true }).UsePlatformDetect().LogToTrace();
}
