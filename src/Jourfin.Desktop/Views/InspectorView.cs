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
/// The inspector, docked right at 384 px (JOURFIN_UX.md §2.4): an icon square, an uppercase type label with a subtitle,
/// "···" and close; the title; a tab strip; sections with uppercase labels.
/// </summary>
public static class InspectorView
{
    private static string tab = "Details";

    /// <summary>Builds the inspector for the selection.</summary>
    public static Control Build(MainWindow w, Selection selection)
    {
        var m = w.Model;
        var s = m.Strings;
        var d = m.Workspace!.Document;
        string type, subtitle, title;
        Control icon;
        string[] tabs;
        Func<string, Control> body;
        Func<Task>? rename;

        Func<Task>? remove = null;
        switch (selection.Kind)
        {
            case "output" when d.Productions.FirstOrDefault(p => p.Id.Value == selection.Id) is { } p:
                type = s["Output"];
                subtitle = s["Kind." + p.Kind.Value];
                title = p.Title;
                icon = Ui.KindMark(w, p.Kind.Value, 26);
                tabs = ["Details", "Pages"];
                rename = () => m.RenameOutputAsync(p.Id.Value);
                remove = () => m.RemoveOutputAsync(p.Id.Value);
                body = t => t == "Details" ? OutputDetails(m, p) : Ui.Text(s.Format("PagesEmptyFor", s["Kind." + p.Kind.Value]), "muted").Also(x => x.TextWrapping = TextWrapping.Wrap);
                break;
            case "element" when m.Selected.FirstOrDefault(e => e.Id.Value == selection.Id) is { } element:
                type = s["Element"];
                subtitle = m.SelectedElements.Count > 1 ? s.Format("ElementsSelected", m.SelectedElements.Count) : s["PageElement"];
                title = m.Describe(element);
                icon = Ui.Icon(element switch { TextElement => "type", MapElement => "map", MediaElement => "image", _ => "square" }, 18, "Accent");
                tabs = ["Details"];
                rename = null;
                remove = () => { m.RemoveSelection(); return Task.CompletedTask; };
                body = _ => ElementInspector.Build(m, element);
                break;
            case "chapter" when d.Storyboard.Chapters.FirstOrDefault(c => c.Id.Value == selection.Id) is { } c:
                type = s["Chapter"];
                subtitle = c.Title.IsOverridden || c.Title.Suggestion is null ? s["ByHand"] : s["Suggested"];
                title = c.Title.Value;
                icon = Ui.Icon("layout-grid", 18, "Accent");
                tabs = ["Details", "Photos"];
                rename = () => m.RenameChapterAsync(c.Id.Value);
                body = t => t == "Details" ? ChapterDetails(m, c) : Ui.Text(s["ChapterPhotosLater"], "muted").Also(x => x.TextWrapping = TextWrapping.Wrap);
                break;
            case "media" when d.Library.FirstOrDefault(x => x.Id.Value == selection.Id) is { } item:
                type = s[item.Kind == MediaKind.Video ? "Video" : "Photo"];
                subtitle = string.Join(" · ", new[] { item.Camera, item.Width > 0 ? $"{item.Width} × {item.Height}" : null, item.Name }.Where(x => x is not null));
                title = item.Caption ?? item.Name;
                icon = Ui.Icon(item.Kind == MediaKind.Video ? "video" : "image", 18, "Accent");
                tabs = ["Details", "UsedIn"];
                rename = null;
                remove = () => m.RemoveMediaAsync(item.Id.Value);
                body = t => t == "Details" ? MediaDetails(m, item) : UsedIn(m, item);
                break;
            default:
                type = s["Project"];
                subtitle = s[d.Mode == StorageMode.Portable ? "Portable" : "Linked"];
                title = d.Title;
                icon = Ui.ProjectAvatar(d.Title, d.Id.Value, 26);
                tabs = ["Details", "Storage"];
                rename = m.RenameProjectAsync;
                body = t => t == "Details" ? ProjectDetails(m, d) : StorageDetails(m, d);
                break;
        }
        if (!tabs.Contains(tab)) tab = tabs[0];

        var square = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(10), Child = icon.Also(i => i.HorizontalAlignment = HorizontalAlignment.Center) }.Res(Border.BackgroundProperty, "Accent.Soft");
        var more = Ui.IconButton("ellipsis", s["More"], "small");
        var menu = new MenuFlyout();
        if (rename is not null)
        {
            var renameItem = new MenuItem { Header = s["Rename"] + "…", Icon = Ui.Icon("pencil", 16) };
            renameItem.Click += async (_, _) => await rename();
            menu.Items.Add(renameItem);
        }
        if (remove is not null)
        {
            var removeItem = new MenuItem { Header = s["Remove"] + "…", Icon = Ui.Icon("trash-2", 16) };
            removeItem.Click += async (_, _) => await remove();
            menu.Items.Add(removeItem);
        }
        more.Flyout = menu;
        var close = Ui.IconButton("x", s["CloseInspector"], "small");
        close.Click += (_, _) => m.Select(null);
        var head = Ui.Columns("Auto,*,Auto,Auto", square, Ui.V(1, Ui.Text(type.ToUpper(s.Culture), "overline"), Ui.Line(subtitle, "caption")).Margin(12, 0, 8, 0), more, close);
        var titleBlock = new TextBlock { Text = title, Classes = { "h2" }, TextWrapping = TextWrapping.Wrap };
        var strip = ShellViews.Segmented(tabs.Select(t => (t, s["Tab." + t], (string?)null)), tab, t => { tab = t; m.Refresh(); });
        var content = Ui.V(16, head, titleBlock, strip, body(tab));
        content.Margin = new Thickness(20, 18, 20, 20);
        AutomationProperties.SetName(content, type + ": " + title);
        return new ScrollViewer { Content = content };
    }

    private static Control Row(string label, string value) =>
        Ui.Columns("140,*", Ui.Text(label, "label"), new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap }).Margin(0, 4);

    private static Control ProjectDetails(ShellModel m, Project d)
    {
        var s = m.Strings;
        var section = Ui.V(2,
            Row(s["Field.File"], m.Workspace!.Path),
            Row(s["Field.Created"], d.Manifest.Created.ToDateTimeOffset().ToLocalTime().ToString("g", s.Culture)),
            Row(s["Field.Saved"], m.Workspace.LastSaved.ToDateTimeOffset().ToLocalTime().ToString("g", s.Culture)),
            Row(s["Field.Outputs"], d.Productions.Count.ToString(s.Culture)),
            Row(s["Field.Chapters"], d.Storyboard.Chapters.Count.ToString(s.Culture)),
            Row(s["Field.Photos"], d.Library.Count.ToString(s.Culture)),
            Row(s["Field.Trips"], d.Trips.Count.ToString(s.Culture)),
            m.ShowIds ? Row("Id", d.Id.ToString()) : null);
        return Ui.Section(s["Section.Project"], section);
    }

    private static Control MediaDetails(ShellModel m, MediaItem item)
    {
        var s = m.Strings;
        var preview = new Image { Source = m.Thumbnail(item, 1024) ?? m.Thumbnail(item), Stretch = Stretch.Uniform, MaxHeight = 260 };
        AutomationProperties.SetName(preview, PhotosView.Describe(m, item));
        // The time where the photo was taken, as the camera saw it, never converted to this computer's zone.
        var when = item.Taken switch
        {
            null => s["NoTime"],
            { Wall: { } wall, Instant: { } at } => wall.ToString("f", s.Culture) + " (UTC" + NodaTime.Offset.FromTicks((wall.InUtc().ToInstant() - at).BclCompatibleTicks).ToString("+HH:mm", System.Globalization.CultureInfo.InvariantCulture) + ")",
            { Instant: { } at } => at.InUtc().ToString("f", s.Culture) + " UTC",
            { Wall: { } wall } => s.Format("WallTimeUncalibrated", wall.ToString("f", s.Culture)),
            _ => s["NoTime"],
        };
        var place = item.Position is { } p
            ? $"{p.Latitude.ToString("0.#####", s.Culture)}, {p.Longitude.ToString("0.#####", s.Culture)} · {s["Provenance." + p.Provenance]}"
            : s["NoPlace"];
        var source = m.Workspace!.Document.Sources.FirstOrDefault(x => x.Id == item.Source);
        Control? ask = null;
        if (!item.Projection.IsOverridden && item.Projection.Suggestion is { Value: Projection.Equirectangular } && item.Projection.Value == Projection.Flat)
        {
            // An unmarked 2:1 image: asked once, never assumed.
            var yes = Ui.Button(s["Treat360Yes"], "globe", "compact");
            yes.Click += (_, _) => m.SetProjection(item.Id.Value, true);
            var no = Ui.Button(s["Treat360No"], null, "ghost", "compact");
            no.Click += (_, _) => m.SetProjection(item.Id.Value, false);
            ask = Ui.Card(Ui.V(8, Ui.Text(s["Treat360Question"], "strong"), Ui.Text(s["Treat360Why"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap), Ui.H(6, yes, no)), 12);
        }
        Control? toTrack = null;
        if (item.Taken?.Instant is { } taken && m.TrackAround(taken) is { } track)
        {
            var open = Ui.Button(s.Format("ShowOnTrack", track.Name), "route", "compact");
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Click += (_, _) => m.OpenTrackAt(track.Id, taken);
            toTrack = open;
        }
        // Time and place by hand (T09): each is a command, undoable, and stays through every rebuild.
        var timeAndPlace = Ui.Flow(6);
        var writable = !m.Workspace!.ReadOnly;
        if (item.Camera is not null && item.Taken?.Wall is not null)
        {
            timeAndPlace.Children.Add(Ui.Button(s["SetWhenTaken"], "clock", "compact").Also(b => { b.IsEnabled = writable; b.Click += async (_, _) => await m.AnchorPhotoAsync(item.Id); }));
        }
        if (item.Gps is { } fix && item.Position is { Provenance: not Provenance.Manual })
        {
            timeAndPlace.Children.Add(Ui.Button(s["UseOwnGps"], "map-pin", "compact").Also(b => { b.IsEnabled = writable; b.Click += (_, _) => m.PlaceMediaAt([item.Id], new Jourfin.Geo.GeoPoint(fix.Latitude, fix.Longitude)); }));
        }
        if (item.Position is { Provenance: Provenance.Manual })
        {
            timeAndPlace.Children.Add(Ui.Button(s["ClearPlacement"], "rotate-ccw", "ghost", "compact").Also(b => { b.IsEnabled = writable; b.Click += (_, _) => m.ClearPlacementOf([item.Id]); }));
        }
        // A linked original that changed or went missing, with what can be done about it.
        Control? original = null;
        if (m.Workspace!.OriginalChecks.FirstOrDefault(d => d.Subject == item.Id.Value) is { } check)
        {
            var actions = Ui.H(6);
            if (check.Code == Jourfin.Application.Media.Originals.Changed)
            {
                var accept = Ui.Button(s["UseNewVersion"], "refresh-cw", "compact");
                accept.Click += async (_, _) => await m.UseNewVersionAsync(item.Id.Value);
                actions.Children.Add(accept);
            }
            var relink = Ui.Button(s["RelinkPhoto"], "link", "compact", "ghost");
            relink.Click += async (_, _) => await m.RelinkAsync(item.Id.Value);
            actions.Children.Add(relink);
            original = Ui.Card(Ui.V(8, Ui.H(6, Ui.Icon("triangle-alert", 15, "Warning"), Ui.Text(s[check.Code == Jourfin.Application.Media.Originals.Changed ? "OriginalChangedTitle" : "OriginalMissingTitle"], "strong")),
                Ui.Text(m.Message(check), "caption").Also(t => t.TextWrapping = TextWrapping.Wrap), actions), 12);
        }
        return Ui.V(14, preview, original, ask, toTrack, timeAndPlace.Children.Count > 0 ? timeAndPlace : null, Ui.Section(s["Section.Photo"], Ui.V(2,
            Row(s["Field.Taken"], when),
            Row(s["Field.Place"], place),
            Row(s["Field.Camera"], item.Camera ?? s["UnknownCamera"]),
            Row(s["Field.Size"], item.Width > 0 ? $"{item.Width} × {item.Height}" : "—"),
            item.Duration is { } length ? Row(s["Field.Length"], length.ToString(length.TotalHours >= 1 ? "h:mm:ss" : "m:ss", null) + (item.Audio ? "" : " · " + s["NoSound"])) : null,
            item.Motion is { } motion ? Row(s["Field.Motion"], s.Format("MotionClip", motion.Duration.TotalSeconds.ToString("0.#", s.Culture))) : null,
            item.Projection.Value == Projection.Equirectangular ? Row(s["Field.Projection"], s["Projection360"]) : null,
            Row(s["Field.Source"], source?.Kind == SourceKind.Added ? s["AddedFiles"] : source?.Name ?? "—"),
            Row(s["Field.Stored"], s[item.Stored == StoredForm.Original ? "StoredInFile" : "StoredLinked"]),
            item.Tags.Count > 0 ? Row(s["Field.Tags"], string.Join(", ", item.Tags)) : null,
            m.ShowIds ? Row("Id", item.Id.ToString()) : null)));
    }

    private static Control UsedIn(ShellModel m, MediaItem item)
    {
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var uses = d.UsedIn(item.Id).Select(u => d.Productions.First(p => p.Id == u.Production).Title).Distinct().ToList();
        var chapters = d.Storyboard.Chapters.Where(c => c.Media.Value.Contains(item.Id)).Select(c => c.Title.Value).ToList();
        if (uses.Count == 0 && chapters.Count == 0) return Ui.Text(s["NotUsedYetLong"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap);
        return Ui.V(2, [.. uses.Select(u => Row(s["Output"], u)), .. chapters.Select(c => Row(s["Chapter"], c))]);
    }

    private static Control StorageDetails(ShellModel m, Project d)
    {
        var s = m.Strings;
        var portable = d.Mode == StorageMode.Portable;
        return Ui.Section(s["StorageMode"], Ui.V(8,
            Ui.Text(s[portable ? "Portable" : "Linked"], "strong"),
            Ui.Text(s[portable ? "PortableExplain" : "LinkedExplain"], "muted").Also(t => t.TextWrapping = TextWrapping.Wrap),
            Row(s["Field.Size"], m.Size(m.Workspace!.FileSize)),
            Ui.Text(s["StorageModeChangeLater"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)));
    }

    private static Control OutputDetails(ShellModel m, Production p)
    {
        var s = m.Strings;
        var unit = p.Unit == PageUnit.Millimetres ? "mm" : "px";
        return Ui.Section(s["Section.Output"], Ui.V(2,
            Row(s["Field.Kind"], s["Kind." + p.Kind.Value]),
            Row(s["Field.PageSize"], $"{p.PageSize.Width:0} × {p.PageSize.Height:0} {unit}"),
            p.BleedMm is { } bleed ? Row(s["Field.Bleed"], $"{bleed:0.#} mm") : null,
            p.Calendar is { } c ? Row(s["Field.Months"], s.Format("CalendarMonths", c.Months, c.Start.ToString("MMMM yyyy", s.Culture))) : null,
            Row(s["Field.Pages"], p.Pages.Count.ToString(s.Culture)),
            m.ShowIds ? Row("Id", p.Id.ToString()) : null,
            m.Exports?.For(p) is null ? null : Ui.Button(s["ExportMenu"], "download", "compact").Also(b =>
            {
                b.Margin = new Avalonia.Thickness(0, 10, 0, 0);
                b.Click += async (_, _) => await m.ExportAsync(p.Id.Value);
            })), p.Calendar is { } settings && m.OpenProduction?.Id == p.Id ? CalendarSettingsView(m, settings) : null);
    }

    /// <summary>A calendar's settings (T11): year, month or week pages, the week's first day, week numbers, language.</summary>
    private static Control CalendarSettingsView(ShellModel m, CalendarSettings c)
    {
        var s = m.Strings;
        var writable = m.Workspace is { ReadOnly: false };
        var year = new NumericUpDown { Value = c.Start.Year, Minimum = 1900, Maximum = 2200, Increment = 1, FormatString = "0", Width = 130, IsEnabled = writable };
        AutomationProperties.SetName(year, s["Field.Year"]);
        year.ValueChanged += (_, _) => { if (year.Value is { } y && (int)y != c.Start.Year) m.SetCalendar(x => x with { Start = new NodaTime.YearMonth((int)y, x.Start.Month) }); };
        ComboBox Choice(string name, IReadOnlyList<(string Id, string Label)> options, string selected, Action<string> set)
        {
            var box = new ComboBox { ItemsSource = options.Select(o => o.Label).ToList(), SelectedIndex = options.ToList().FindIndex(o => o.Id == selected), MinWidth = 160, IsEnabled = writable };
            AutomationProperties.SetName(box, name);
            box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0 && options[box.SelectedIndex].Id != selected) set(options[box.SelectedIndex].Id); };
            return box;
        }
        var layout = Choice(s["Field.CalendarLayout"], [("month", s["CalendarLayout.Month"]), ("week", s["CalendarLayout.Week"])], c.Layout == CalendarLayout.Month ? "month" : "week",
            v => m.SetCalendar(x => x with { Layout = v == "week" ? CalendarLayout.Week : CalendarLayout.Month }));
        var start = Choice(s["Field.WeekStart"], [("monday", s.Culture.DateTimeFormat.DayNames[1]), ("sunday", s.Culture.DateTimeFormat.DayNames[0]), ("saturday", s.Culture.DateTimeFormat.DayNames[6])],
            c.WeekStart.ToString().ToLowerInvariant(), v => m.SetCalendar(x => x with { WeekStart = Enum.Parse<NodaTime.IsoDayOfWeek>(v, ignoreCase: true) }));
        var language = Choice(s["Field.CalendarLanguage"], [("en", "English"), ("de", "Deutsch"), ("fr", "Français"), ("ja", "日本語")], c.Locale, v => m.SetCalendar(x => x with { Locale = v }));
        var numbers = new ToggleSwitch { IsChecked = c.WeekNumbers, OnContent = null, OffContent = null, IsEnabled = writable };
        AutomationProperties.SetName(numbers, s["Field.WeekNumbers"]);
        numbers.IsCheckedChanged += (_, _) => m.SetCalendar(x => x with { WeekNumbers = numbers.IsChecked == true });
        Control Field(string label, Control control) => Ui.V(4, Ui.Text(label, "label"), control.Also(c => c.HorizontalAlignment = HorizontalAlignment.Left));
        return Ui.Section(s["Section.Calendar"], Ui.V(8,
            Field(s["Field.Year"], year), Field(s["Field.CalendarLayout"], layout), Field(s["Field.WeekStart"], start),
            Field(s["Field.WeekNumbers"], numbers), Field(s["Field.CalendarLanguage"], language),
            Ui.Text(s["CalendarLayoutHint"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 320; t.HorizontalAlignment = HorizontalAlignment.Left; })));
    }

    private static Control ChapterDetails(ShellModel m, Chapter c)
    {
        var s = m.Strings;
        return Ui.V(14,
            Ui.Section(s["Section.Chapter"], Ui.V(2,
                Row(s["Field.Title"], c.Title.Value),
                Row(s["Field.Photos"], c.Media.Value.Count.ToString(s.Culture)),
                m.ShowIds ? Row("Id", c.Id.ToString()) : null)),
            Ui.Text(c.Title.Suggestion is null ? s["ChapterTitleYours"] : s["ChapterTitleSuggested"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap));
    }
}
