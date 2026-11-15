using Avalonia;
namespace Jourfin.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().With(new X11PlatformOptions { WmClass = "Jourfin", OverlayPopups = true }).UsePlatformDetect().LogToTrace();
}
