using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Jourfin.Application;
using Jourfin.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Jourfin.Desktop;

/// <summary>The application: resources, services, the first window and what the command line asked for.</summary>
public partial class App : Avalonia.Application
{
    /// <summary>The services of the composition root.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new LocalStore());
        Services = services.BuildServiceProvider();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = Services.GetRequiredService<LocalStore>();
            // Jourfold finds Jourfin through this file (docs/jourfold-integration.md §1).
            try
            {
                LauncherFile.Write(store.Root, LauncherFile.ThisExecutable(), AppInfo.Version);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("The launcher file could not be written: " + e.Message);
            }
            var window = new MainWindow();
            desktop.MainWindow = window;
            var request = StartRequest.Parse(desktop.Args ?? []);
            window.Opened += async (_, _) =>
            {
                // What's new once after an update, then a look for a newer version (GitHub builds only, once a day).
                await window.Model.ShowWhatsNewAsync();
                _ = window.Model.CheckForUpdatesAsync();
                if (request.Open is { } file) await window.Model.OpenAsync(file);
                if (request.FromTrip is { } trip)
                {
                    window.Model.FromTrip = trip;
                    window.Model.FromTripTitle = request.Title;
                    window.Model.Refresh();
                }
            };
            if (OperatingSystem.IsMacOS()) NativeMenu.SetMenu(this, AppMenu(window));
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static NativeMenu AppMenu(MainWindow window)
    {
        var strings = window.Model.Strings;
        var about = new NativeMenuItem(strings["AboutJourfin"]);
        about.Click += async (_, _) => await window.Model.Interaction.AboutAsync(window.Model);
        var settings = new NativeMenuItem(strings["Settings"] + "…");
        settings.Click += async (_, _) => await window.Model.Interaction.SettingsAsync(window.Model);
        var whatsNew = new NativeMenuItem(strings["WhatsNewInJourfin"]);
        whatsNew.Click += async (_, _) => await window.Model.VersionHistoryAsync();
        return new NativeMenu { Items = { about, whatsNew, new NativeMenuItemSeparator(), settings } };
    }
}

/// <summary>What the command line asks the window to do.</summary>
/// <param name="Open">A project to open: <c>--open FILE</c> or a file passed by the system.</param>
/// <param name="FromTrip">A Jourfold trip folder: <c>--from-trip FOLDER</c>.</param>
/// <param name="Title">The trip's title for a new project: <c>--title TITLE</c>.</param>
/// <param name="Variant">
/// The variant Jourfold is on: <c>--variant BRANCH</c>. It is the one checked out in the trip's folder, which is the one
/// Jourfin reads, so it is kept for what the start screen says (jourfold-integration.md §2).
/// </param>
public sealed record StartRequest(string? Open, string? FromTrip, string? Title = null, string? Variant = null)
{
    /// <summary>Reads the arguments; unknown ones are ignored, <c>jourfin://</c> links are reserved for the Jourfold handoff.</summary>
    public static StartRequest Parse(IReadOnlyList<string> args)
    {
        string? open = null, trip = null, title = null, variant = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == "--open" && i + 1 < args.Count) open = args[++i];
            else if (args[i] == "--from-trip" && i + 1 < args.Count) trip = args[++i];
            else if (args[i] == "--title" && i + 1 < args.Count) title = args[++i];
            else if (args[i] == "--variant" && i + 1 < args.Count) variant = args[++i];
            else if (!args[i].StartsWith('-') && args[i].EndsWith(".jourfin", StringComparison.OrdinalIgnoreCase)) open = args[i];
        }
        return new StartRequest(open, trip, title, variant);
    }
}
