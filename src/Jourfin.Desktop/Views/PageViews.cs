using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.UI;

namespace Jourfin.Desktop;

/// <summary>
/// The pages of the workspace. In 0.1 most are empty states that say what will appear and offer the one action that
/// exists; Outputs and Storyboard list what the project holds.
/// </summary>
public static class PageViews
{
    /// <summary>The content of the current page.</summary>
    public static Control Build(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        Button Action(string key, string icon, Func<Task>? run, bool primary = true)
        {
            var b = Ui.Button(s[key], icon, primary ? "primary" : "");
            if (run is null)
            {
                b.IsEnabled = false;
                ToolTip.SetTip(b, s["ComesIn02"]);
            }
            else
            {
                b.Click += async (_, _) => await run();
            }
            return b;
        }
        switch (m.Page)
        {
            case "Outputs" when d.Productions.Count > 0:
                return Ui.Scroll(Outputs(w), 24);
            case "Storyboard" when d.Storyboard.Chapters.Count > 0:
                return Ui.Scroll(Chapters(w), 24);
            case "Trips" when d.Trips.Count > 0:
                return Ui.Scroll(Trips(w), 24);
            case "Photos" when d.Library.Count > 0:
                return PhotosView.Build(w);
            case "Sources" when d.Sources.Any(x => x.Kind != Jourfin.Core.Model.SourceKind.Added):
                return Ui.Scroll(Sources(w), 24);
            case "Pages" when m.CurrentOutput is { } id && d.Productions.FirstOrDefault(p => p.Id.Value == id) is { } output:
                return Ui.EmptyState("file", output.Title, s.Format("PagesEmptyFor", s["Kind." + output.Kind.Value]));
        }
        return m.Page switch
        {
            "Trips" => Ui.EmptyState("map-pin", s["TripsEmptyTitle"], s["TripsEmptyBody"], Action("LinkTrip", "plus", null)),
            "Photos" => Ui.EmptyState("images", s["PhotosEmptyTitle"], s["PhotosEmptyBody"], Action("AddPhotos", "plus", m.AddPhotosAsync), Action("AddSource", "folder-open", m.AddSourceAsync, false)),
            "Sources" => Ui.EmptyState("folder", s["SourcesEmptyTitle"], s["SourcesEmptyBody"], Action("AddSource", "plus", m.AddSourceAsync)),
            "Tracks" => Ui.EmptyState("route", s["TracksEmptyTitle"], s["TracksEmptyBody"], Action("AddTrack", "plus", null)),
            "Timeline" => Ui.EmptyState("chart-gantt", s["TimelineEmptyTitle"], s["TimelineEmptyBody"]),
            "Map" => MapPage(w),
            "Storyboard" => Ui.EmptyState("layout-grid", s["StoryboardEmptyTitle"], s["StoryboardEmptyBody"], Action("NewChapter", "plus", m.NewChapterAsync)),
            "Pages" => Ui.EmptyState("book-open", s["PagesEmptyTitle"], s["PagesEmptyBody"], Action("NewOutput", "plus", m.NewOutputAsync)),
            _ => Ui.EmptyState("layers", s["OutputsEmptyTitle"], s["OutputsEmptyBody"], Action("NewOutput", "plus", m.NewOutputAsync)),
        };
    }

    /// <summary>The sources with their folder, how many items come from each, and whether the folder is there.</summary>
    private static Control Sources(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var list = Ui.V(10);
        foreach (var source in d.Sources.Where(x => x.Kind != Jourfin.Core.Model.SourceKind.Added))
        {
            var count = d.Library.Count(x => x.Source == source.Id);
            var there = source.Root is { } root && Directory.Exists(root);
            var rescan = Ui.Button(s["Rescan"], "refresh-cw", "ghost", "compact");
            rescan.Click += async (_, _) => { if (source.Root is { } r) await m.ImportAsync([r], source.Id); };
            rescan.IsEnabled = there && !m.Workspace!.ReadOnly;
            var card = Ui.Card(Ui.Columns("Auto,*,Auto",
                Ui.Icon("folder", 22, "Accent").Margin(0, 0, 12, 0),
                Ui.V(2, Ui.Text(source.Name ?? source.Root ?? "", "strong"), Ui.Text(source.Root ?? "", "caption"),
                    Ui.Text(there ? s.Format("SourceItems", count) : s["SourceMissing"], there ? "muted" : "warning")),
                rescan), 14);
            AutomationProperties.SetName(card, (source.Name ?? "") + ", " + (there ? s.Format("SourceItems", count) : s["SourceMissing"]));
            list.Children.Add(card);
        }
        list.Children.Add(Ui.Button(s["AddSource"], "plus", "primary").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Click += async (_, _) => await m.AddSourceAsync(); }));
        return list;
    }

    /// <summary>The whole project on one map (T01: the map itself; photos, tracks and places arrive with T09).</summary>
    private static Control MapPage(MainWindow w)
    {
        var s = w.Model.Strings;
        // Photos that know their place, as markers; tracks and trip places follow with the timeline (T09).
        var placed = w.Model.Workspace!.Document.Library.Where(x => x.Position is not null).Select(x => new Jourfin.Geo.GeoPoint(x.Position!.Latitude, x.Position.Longitude)).ToList();
        var map = new MapView
        {
            Language = s.Language,
            Markers = [.. placed.Select(p => new Jourfin.Rendering.Maps.MapMarker(p))],
            Content = Jourfin.Geo.GeoBounds.Of(placed),
        };
        Avalonia.Automation.AutomationProperties.SetName(map, s["Map"]);
        Avalonia.Automation.AutomationProperties.SetHelpText(map, s["MapKeys"]);
        var note = new Border
        {
            Child = Ui.EmptyState("map", s["MapEmptyTitle"], s["MapEmptyBody"]).Also(e => e.Margin = new Thickness(24, 16)),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(24),
            MaxWidth = 520,
        }.Res(Border.BackgroundProperty, "Bg.Surface").Res(Border.BorderBrushProperty, "Line");
        return placed.Count > 0 ? map : new Grid { Children = { map, note } };
    }

    private static Control Outputs(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var grid = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
        foreach (var p in m.Workspace!.Document.Productions)
        {
            var size = p.Unit == PageUnit.Millimetres ? $"{p.PageSize.Width:0} × {p.PageSize.Height:0} mm" : $"{p.PageSize.Width:0} × {p.PageSize.Height:0} px";
            var content = Ui.V(8, Ui.KindMark(w, p.Kind.Value, 48), Ui.Line(p.Title, "h3"), Ui.Text(s["Kind." + p.Kind.Value], "muted"),
                Ui.Text(s.Format("PagesAndSize", p.Pages.Count, size), "caption"));
            content.Margin = new Thickness(16);
            var card = new Button { Width = 240, Content = content, Tag = p.Id.Value }.Classed("card").Named(p.Title + ", " + s["Kind." + p.Kind.Value]);
            if (m.Selection?.Id == p.Id.Value) card.Classes.Add("selected");
            card.Click += (_, _) => m.Select(new Selection("output", p.Id.Value));
            card.DoubleTapped += (_, _) => m.OpenOutput(p.Id.Value);
            grid.Children.Add(card);
        }
        return grid;
    }

    private static Control Chapters(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = Ui.V(6);
        list.MaxWidth = 760;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        list.Children.Add(Ui.Text(s["StoryboardIntro"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap).Margin(0, 0, 0, 8));
        foreach (var c in m.Workspace!.Document.Storyboard.Chapters)
        {
            var origin = c.Title.IsOverridden || c.Title.Suggestion is null ? s["ByHand"] : s["Suggested"];
            var row = new Button
            {
                Content = Ui.Columns("Auto,*,Auto", Ui.Icon("layout-grid", 17, "Accent"), Ui.V(1, Ui.Line(c.Title.Value, "title"), Ui.Text(s.Format("ChapterLine", c.Media.Value.Count, origin), "caption")).Margin(12, 0), Ui.Icon("chevron-right", 14, "Text.Subtle")),
                Tag = c.Id.Value,
            }.Classed("row").Named(c.Title.Value);
            if (m.Selection?.Id == c.Id.Value) row.Classes.Add("selected");
            row.Click += (_, _) => m.Select(new Selection("chapter", c.Id.Value));
            list.Children.Add(row);
        }
        return list;
    }

    private static Control Trips(MainWindow w)
    {
        var m = w.Model;
        var s = m.Strings;
        var list = Ui.V(10);
        list.MaxWidth = 760;
        list.HorizontalAlignment = HorizontalAlignment.Left;
        foreach (var t in m.Workspace!.Document.Trips)
        {
            var exists = Directory.Exists(t.Path);
            list.Children.Add(Ui.Card(Ui.Columns("Auto,*", Ui.Icon("map-pin", 20, "Accent"), Ui.V(3,
                Ui.Text(Path.GetFileName(t.Path.TrimEnd('/', '\\')), "title"),
                Ui.Text(t.Path, "caption"),
                Ui.Text(exists ? s["TripReadIn02"] : s["TripFolderMissing"], exists ? "muted" : "caption").Also(x => x.TextWrapping = TextWrapping.Wrap)).Margin(12, 0, 0, 0)), 14));
        }
        return list;
    }
}
