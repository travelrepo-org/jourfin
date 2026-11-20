using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Application;
using Jourfin.UI;

namespace Jourfin.Desktop;

public sealed partial class Dialogs
{
    /// <summary>
    /// The About window in Jourfold's layout (JOURFIN_UX.md §2.7): the mark, the version with its code name and build,
    /// cards for Jourfin, TravelRepo, Jourfold and tools and data, the open-source components, the system line.
    /// </summary>
    public async Task AboutAsync(ShellModel model)
    {
        var s = model.Strings;
        var info = AboutInfo.Collect(model);
        var mark = new Image { Source = owner.FindResource("Brand.Mark") as IImage, Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Center };
        var version = s.Format("AboutVersion", info.Version, info.CodeName) + (info.Commit is null ? "" : ", " + s.Format("AboutBuild", info.Commit));
        var header = Ui.Columns("Auto,*", mark, Ui.V(2, Ui.Text("Jourfin", "h1"), new SelectableTextBlock { Text = version }.Classed("muted"), Ui.Text(s["Tagline"], "caption"))
            .Also(v => { v.Margin = new Thickness(18, 0, 0, 0); v.VerticalAlignment = VerticalAlignment.Center; }));

        Button TextButton(string key, string title, string text, bool markdown = false)
        {
            var b = Ui.Button(s[key], "file-text", "ghost", "compact");
            b.Click += async (_, _) => await ReadTextAsync(title, text, markdown);
            return b;
        }
        Button Link(string key, string url)
        {
            var b = Ui.Button(s[key], "external-link", "ghost", "compact");
            b.Click += (_, _) => Open(url);
            ToolTip.SetTip(b, url);
            return b;
        }
        Control Actions(params Control?[] buttons) => Ui.H(4, buttons).Also(h => h.Margin = new Thickness(-8, 4, 0, 0));
        Control Card(string title, string? detail, string body, Control? actions) => Ui.Card(Ui.V(4,
            Ui.H(8, Ui.Text(title, "strong"), detail is null ? null : Ui.Text(detail, "caption")),
            body.Length == 0 ? null : Ui.Text(body, "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
            actions), 14);

        var body = Ui.V(12, header.Margin(0, 0, 0, 6));
        body.Children.Add(Card("Jourfin", null, s["AboutJourfinLicense"],
            Actions(TextButton("ReadLicense", "GPL-3.0-or-later", Bundled.Text("Jourfin.LICENSE")), info.Source is null ? null : Link("SourceCode", info.Source))));
        body.Children.Add(Card("TravelRepo", s.Format("AboutTravelRepoVersion", info.TravelRepoVersion, "1.0"), s["AboutTravelRepo"],
            Actions(Link("SourceCode", "https://github.com/travelrepo-org/travelrepo"))));
        var jourfold = model.Jourfold;
        body.Children.Add(Card("Jourfold", jourfold.Found ? jourfold.Version is { } v ? s.Format("JourfoldFoundVersion", v) : s["JourfoldFound"] : s["JourfoldNotFound"], s["AboutJourfold"], null));
        body.Children.Add(Card(s["ToolsAndData"], null, s["AboutTools"], null));
        body.Children.Add(Ui.Text(s["OpenSourceComponents"], "h3").Margin(0, 8, 0, 0));
        var folder = new[] { Path.Combine(AppContext.BaseDirectory, "licenses"), Path.Combine(AppContext.BaseDirectory, "..", "Resources", "licenses") }.FirstOrDefault(Directory.Exists);
        var files = folder is null ? null : Ui.Button(s["LicenseFiles"], "folder-open", "ghost", "compact").Also(b => b.Click += (_, _) => Open(folder));
        body.Children.Add(Ui.V(4, Ui.Text(s["OpenSourceComponentsHint"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
            Actions(TextButton("ViewNotices", s["OpenSourceComponents"], Bundled.Text("Jourfin.NOTICES")), files)));
        body.Children.Add(new SelectableTextBlock { Text = info.Platform, TextWrapping = TextWrapping.Wrap }.Classed("caption").Margin(0, 8, 0, 0));

        var copy = Ui.Button(s["CopyDetails"], "copy", "ghost");
        var history = Ui.Button(s["VersionHistory"], "history", "ghost");
        var close = Action("Close", true);
        var sheet = new DialogSheet(s["AboutJourfin"], Ui.V(12, body, Footer(history, copy, close)), 600);
        history.Click += async (_, _) => { sheet.Close(); await model.VersionHistoryAsync(); };
        copy.Click += async (_, _) => { await CopyAsync(info.Text(s)); Toast(s["Copied"]); };
        close.Click += (_, _) => sheet.Close();
        await sheet.ShowDialog(owner);
    }

    private async Task ReadTextAsync(string title, string text, bool markdown)
    {
        var close = Action("Close", true);
        var copy = Ui.Button(S["Copy"], "copy", "ghost");
        var content = new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontFamily = markdown ? FontFamily.Default : FontFamily.Parse("monospace"), FontSize = 12 };
        var sheet = new DialogSheet(title, Ui.V(16, new ScrollViewer { MaxHeight = 520, Content = content.Margin(0, 0, 12, 0) }, Footer(copy, close)), 760);
        close.Click += (_, _) => sheet.Close();
        copy.Click += async (_, _) => { await CopyAsync(text); Toast(S["Copied"]); };
        await sheet.ShowDialog(owner);
    }
}

/// <summary>Texts bundled in the desktop assembly: the license and the notices.</summary>
public static class Bundled
{
    /// <summary>A bundled text by its resource name.</summary>
    public static string Text(string name)
    {
        using var stream = typeof(Bundled).Assembly.GetManifestResourceStream(name);
        if (stream is null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>What the About window and "Copy details" show.</summary>
public sealed record AboutInfo(string Version, string CodeName, string? Commit, string? Source, string TravelRepoVersion, string? Jourfold, string Platform)
{
    /// <summary>Collects the information.</summary>
    public static AboutInfo Collect(ShellModel model)
    {
        string? Metadata(string key) => typeof(AboutInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value;
        var travelrepo = Metadata("TravelRepoVersion");
        var source = Metadata("RepositoryUrl");
        var platform = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} · .NET {Environment.Version} · Avalonia {typeof(Avalonia.Application).Assembly.GetName().Version?.ToString(3)}";
        var jourfold = model.Jourfold.Found ? model.Jourfold.Version ?? "found" : null;
        return new AboutInfo(AppInfo.Version, AppInfo.CodeName, AppInfo.Commit, source, travelrepo ?? "?", jourfold, platform);
    }

    /// <summary>The details as plain text, for bug reports.</summary>
    public string Text(Strings s) => string.Join('\n',
        $"Jourfin {Version} “{CodeName}”" + (Commit is null ? "" : $" ({Commit})"),
        $"TravelRepo {TravelRepoVersion}, format jourfin/1.0",
        "Jourfold: " + (Jourfold ?? "not found"),
        Platform);
}
