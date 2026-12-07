using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Core;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The bell's flyout (JOURFIN_UX.md §2.3): Things to check, each with Show, Later and Done, errors that block an export
/// marked with an icon and words; and Working, the background work.
/// </summary>
public static class BellView
{
    /// <summary>Builds the flyout's content.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var panel = Ui.V(10);
        panel.Width = 400;
        panel.Margin = new Thickness(4);
        panel.Children.Add(Ui.Text(s["ThingsToCheck"], "h3"));
        var checks = m.Checks();
        if (checks.Count == 0) panel.Children.Add(Ui.Text(s["NothingToCheckLong"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap));
        foreach (var d in checks)
        {
            var blocks = d.Severity == Severity.Error;
            var head = Ui.H(6, Ui.Icon(blocks ? "triangle-alert" : "info", 15, blocks ? "Danger" : "Info"), Ui.Text(d.Code, "strong"),
                blocks ? Ui.Pill(s["BlocksExport"], null, "Danger.Soft", "Danger") : null);
            var show = Ui.Button(s["Show"], null, "compact");
            show.Click += (_, _) =>
            {
                m.BellOpen = false;
                if (d.Subject is { } id && m.Workspace!.Document.Library.Any(x => x.Id.Value == id))
                {
                    m.Navigate("Photos");
                    m.SelectMedia(id, false);
                }
                else m.Select(d.Subject is not null ? new Selection("project", m.Workspace!.Document.Id.Value) : null);
            };
            var later = Ui.Button(s["Later"], null, "compact", "ghost");
            later.Click += (_, _) => m.Later(d);
            var done = Ui.Button(s["Done"], null, "compact", "ghost");
            done.Click += (_, _) => m.Done(d);
            var card = Ui.Card(Ui.V(6, head, Ui.Text(m.Message(d), "muted").Also(t => t.TextWrapping = TextWrapping.Wrap), Ui.H(6, show, later, done)), 12);
            AutomationProperties.SetName(card, (blocks ? s["BlocksExport"] + ": " : "") + m.Message(d));
            panel.Children.Add(card);
        }
        panel.Children.Add(Ui.Text(s["Working"], "h3").Margin(0, 6, 0, 0));
        if (m.Work.Count == 0) panel.Children.Add(Ui.Text(s["NothingRunning"], "muted"));
        foreach (var item in m.Work)
        {
            var bar = new ProgressBar { IsIndeterminate = item.Progress is null && !item.Done, Value = (item.Progress ?? 0) * 100, Maximum = 100, Height = 4, MinHeight = 4 };
            AutomationProperties.SetName(bar, item.Title);
            panel.Children.Add(Ui.Card(Ui.V(6, Ui.Text(item.Title, "strong"), bar), 12));
        }
        panel.Children.Add(Ui.Text(s["BellFootnote"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap).Margin(0, 4, 0, 0));
        return new ScrollViewer { Content = panel, MaxHeight = 560 };
    }
}
