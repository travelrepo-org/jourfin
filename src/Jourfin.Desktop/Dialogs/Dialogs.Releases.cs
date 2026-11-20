using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Application;
using Jourfin.UI;

namespace Jourfin.Desktop;

public sealed partial class Dialogs
{
    /// <summary>
    /// Release notes in Jourfold's layout: after an update the highlights with their icons and a way to every change;
    /// from Help and About every release with its date, highlights, changes and fixes, newest first.
    /// </summary>
    /// <param name="releases">The releases to show, newest first.</param>
    /// <param name="highlightsOnly">Whether this is What's new after an update.</param>
    public async Task ReleaseNotesAsync(IReadOnlyList<ReleaseNote> releases, bool highlightsOnly)
    {
        var s = S;
        var language = s.Language;
        static Control Bullet(string text) => Ui.Columns("Auto,*", Ui.Text("•", "muted").Margin(0, 0, 8, 0), new SelectableTextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        var body = Ui.V(18);
        if (highlightsOnly)
        {
            foreach (var release in releases)
            {
                foreach (var entry in release.Highlights.Count > 0 ? release.Highlights : release.Changes)
                {
                    var row = Ui.Columns("Auto,*", Ui.Tile(entry.Icon ?? "sparkles", "Activity", 36),
                        new SelectableTextBlock { Text = entry.Text(language), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }.Margin(14, 0, 0, 0));
                    AutomationProperties.SetName(row, entry.Text(language));
                    body.Children.Add(row);
                }
            }
        }
        else if (releases.Count == 0)
        {
            body.Children.Add(Ui.Text(s["NoReleaseNotes"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap));
        }
        else
        {
            foreach (var release in releases)
            {
                var date = DateTime.TryParse(release.Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    ? day.ToString(language == "de" ? "d. MMMM yyyy" : "d MMMM yyyy", s.Culture)
                    : release.Date;
                var heading = Ui.Flow(8, Ui.Text("Jourfin " + release.Version, "h3"),
                    Ui.Text(s.Format("QuotedName", release.CodeName), "muted").Also(t => t.VerticalAlignment = VerticalAlignment.Center),
                    date is null ? null : Ui.Text(date, "caption").Also(t => t.VerticalAlignment = VerticalAlignment.Center),
                    release.Version == AppInfo.Version ? Ui.Pill(s["InstalledVersion"], "check", "Accent.Soft", "Accent.SoftText") : null);
                var section = Ui.V(6, heading);
                foreach (var (entries, label) in new[] { (release.Highlights, s["ReleaseHighlights"]), (release.Changes, s["ReleaseChanges"]), (release.Fixes, s["ReleaseFixes"]) })
                {
                    if (entries.Count == 0) continue;
                    section.Children.Add(Ui.Text(label, "strong").Margin(0, 4, 0, 0));
                    foreach (var entry in entries) section.Children.Add(Bullet(entry.Text(language)));
                }
                body.Children.Add(section);
            }
        }
        var close = Action(highlightsOnly ? "LetsGo" : "Close", true);
        var all = highlightsOnly ? Ui.Button(s["VersionHistory"], "history", "ghost") : null;
        var title = highlightsOnly && releases.FirstOrDefault() is { } latest ? s.Format("WhatsNewTitle", latest.Version, latest.CodeName) : s["VersionHistory"];
        var sheet = new DialogSheet(title, Ui.V(16, new ScrollViewer { MaxHeight = 520, Content = body.Margin(0, 0, 12, 0) }, Footer(all is null ? [close] : [all, close])), highlightsOnly ? 560 : 700);
        close.Click += (_, _) => sheet.Close();
        if (all is not null) all.Click += (_, _) => { sheet.Close(); _ = ReleaseNotesAsync(ReleaseNotes.All, highlightsOnly: false); };
        await sheet.ShowDialog(owner);
    }
}
