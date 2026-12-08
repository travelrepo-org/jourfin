using Avalonia.Threading;
using Jourfin.Templates;

namespace Jourfin.Desktop;

/// <summary>The user templates folder (TEMPLATES.md §9): read at start and again whenever a file in it changes.</summary>
public sealed partial class ShellModel
{
    private TemplateCatalog? templates;
    private FileSystemWatcher? templateWatcher;
    private DispatcherTimer? templateReload;

    /// <summary>The folder for the person's own templates: <c>&lt;app data&gt;/templates</c>.</summary>
    public string TemplatesFolder => Path.Combine(Store.Root, "templates");

    /// <summary>The templates outside the project: the user folder and the built-in ones, shared by every project.</summary>
    public TemplateCatalog Templates
    {
        get
        {
            if (templates is not null) return templates;
            Directory.CreateDirectory(TemplatesFolder);
            templates = new TemplateCatalog(null, TemplatesFolder);
            WatchTemplates();
            return templates;
        }
    }

    /// <summary>Hot reload: a change in the folder reloads it after a short pause, so authors see their edits in the gallery.</summary>
    private void WatchTemplates()
    {
        try
        {
            templateWatcher = new FileSystemWatcher(TemplatesFolder) { IncludeSubdirectories = true, EnableRaisingEvents = true };
        }
        catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
        {
            return;
        }
        void Changed(object? sender, FileSystemEventArgs e) => Dispatcher.UIThread.Post(() =>
        {
            templateReload ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
            {
                templateReload!.Stop();
                ReloadTemplates();
            });
            templateReload.Stop();
            templateReload.Start();
        });
        templateWatcher.Changed += Changed;
        templateWatcher.Created += Changed;
        templateWatcher.Deleted += Changed;
        templateWatcher.Renamed += (s, e) => Changed(s, e);
    }

    /// <summary>Reads the user templates folder again.</summary>
    public void ReloadTemplates()
    {
        Templates.Reload();
        Refresh();
    }
}
