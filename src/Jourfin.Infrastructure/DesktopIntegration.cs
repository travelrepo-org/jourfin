using System.Text;

namespace Jourfin.Infrastructure;

/// <summary>
/// Registers the installed application on Linux: the menu entry, the icon, the <c>.jourfin</c> file type and the
/// <c>jourfin://</c> scheme, for the current user (<c>Jourfin.Desktop --install-desktop</c>, run by install.sh). Windows
/// and macOS register through the installer and Info.plist. Kept in step with Jourfold's DesktopIntegration.
/// </summary>
public static class DesktopIntegration
{
    /// <summary>Writes the desktop entry, icon and MIME type.</summary>
    /// <param name="applicationDirectory">Where Jourfin.Desktop is.</param>
    /// <param name="dataDirectory">The XDG data folder; null for <c>$XDG_DATA_HOME</c> or <c>~/.local/share</c>.</param>
    /// <returns>The desktop entry's path.</returns>
    public static string InstallLinuxLauncher(string applicationDirectory, string? dataDirectory = null)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        var executable = Path.Combine(Path.GetFullPath(applicationDirectory), "Jourfin.Desktop");
        var iconSource = Path.Combine(applicationDirectory, "branding", "icon-256.png");
        if (!File.Exists(executable) || !File.Exists(iconSource)) throw new FileNotFoundException("Extract the complete Jourfin package before registering it.");
        var data = dataDirectory ?? Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(data)) data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        var utf8 = new UTF8Encoding(false);
        var icons = Path.Combine(data, "icons", "hicolor", "256x256", "apps");
        Directory.CreateDirectory(icons);
        File.Copy(iconSource, Path.Combine(icons, "jourfin.png"), true);
        var mime = Path.Combine(data, "mime", "packages");
        Directory.CreateDirectory(mime);
        File.WriteAllText(Path.Combine(mime, "jourfin.xml"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<mime-info xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\">\n" +
            "  <mime-type type=\"application/vnd.jourfin.project\">\n    <comment>Jourfin project</comment>\n" +
            "    <sub-class-of type=\"application/zip\"/>\n    <glob pattern=\"*.jourfin\"/>\n  </mime-type>\n</mime-info>\n", utf8);
        var applications = Path.Combine(data, "applications");
        Directory.CreateDirectory(applications);
        var path = Path.Combine(applications, "jourfin.desktop");
        File.WriteAllText(path,
            "[Desktop Entry]\nType=Application\nName=Jourfin\nComment=Photo books, slideshows, videos and calendars from trips\n" +
            "Exec=" + QuoteExec(executable) + " %u\nIcon=jourfin\nCategories=Graphics;Photography;\nTerminal=false\nStartupWMClass=Jourfin\n" +
            "MimeType=application/vnd.jourfin.project;x-scheme-handler/jourfin;\n", utf8);
        return path;
    }

    private static string QuoteExec(string value)
    {
        if (value.Contains('\n') || value.Contains('\r')) throw new ArgumentException("Application paths cannot contain line breaks.", nameof(value));
        // Desktop-entry string escaping is applied after Exec argument escaping.
        var escaped = value.Replace("%", "%%").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$");
        return "\"" + escaped.Replace("\\", "\\\\") + "\"";
    }
}
