using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Rendering.Pages;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>
/// The inspector of a page element (T06): its frame as numbers, and per kind the photo's turn, mirror, crop, swap,
/// still and 360° view, the text with its font and bindings, the map's style and layers. Every field is a command.
/// </summary>
public static class ElementInspector
{
    /// <summary>The bindings the "Insert binding" menu offers, with their string keys.</summary>
    public static readonly (string Key, string Binding)[] Bindings =
    [
        ("Binding.ChapterTitle", "{{chapter.title}}"), ("Binding.DayNumber", "{{chapter.day_number}}"), ("Binding.Date", "{{format_date(chapter.date, 'd MMMM yyyy')}}"),
        ("Binding.TripTitle", "{{trip.title}}"), ("Binding.People", "{{join(trip.people, ', ')}}"), ("Binding.PhotoCaption", "{{media.caption}}"),
        ("Binding.PhotoPlace", "{{media.place_name}}"), ("Binding.PageNumber", "{{page.number}}"), ("Binding.Distance", "{{km(chapter.distance_km)}}"),
    ];

    private static NumericUpDown Number(string name, double value, double min, double max, double step, Action<double> set, bool enabled = true)
    {
        var n = new NumericUpDown { Value = (decimal)value, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)step, FormatString = "0.##", Width = 130, IsEnabled = enabled };
        AutomationProperties.SetName(n, name);
        n.ValueChanged += (_, e) =>
        {
            if (e.NewValue is { } v && (double)v != value) set((double)v);
        };
        return n;
    }

    private static Control Field(string label, Control value) => Ui.Columns("120,*", Ui.Text(label, "label").Also(t => t.VerticalAlignment = VerticalAlignment.Center), value).Margin(0, 3);

    /// <summary>The body for an element.</summary>
    public static Control Build(ShellModel m, Element e)
    {
        var s = m.Strings;
        var writable = m.Workspace is { ReadOnly: false };
        var unit = m.OpenProduction?.Unit == PageUnit.Pixels ? "px" : "mm";
        var f = e.Frame;
        var frame = Ui.Section(s["Section.Frame"], Ui.V(2,
            Field(s["Field.X"] + " (" + unit + ")", Number(s["Field.X"], f.X, -1000, 5000, 1, v => m.SetFrame(f with { X = v }), writable)),
            Field(s["Field.Y"] + " (" + unit + ")", Number(s["Field.Y"], f.Y, -1000, 5000, 1, v => m.SetFrame(f with { Y = v }), writable)),
            Field(s["Field.Width"] + " (" + unit + ")", Number(s["Field.Width"], f.Width, 1, 5000, 1, v => m.SetFrame(f with { Width = v }), writable)),
            Field(s["Field.Height"] + " (" + unit + ")", Number(s["Field.Height"], f.Height, 1, 5000, 1, v => m.SetFrame(f with { Height = v }), writable))));
        var sections = Ui.V(16, frame);
        switch (e)
        {
            case MediaElement media:
                sections.Children.Add(Photo(m, media, writable));
                break;
            case TextElement text:
                sections.Children.Add(Text(m, text, writable));
                break;
            case MapElement map:
                sections.Children.Add(Map(m, map, writable));
                break;
        }
        var remove = Ui.Button(s["RemoveElement"], "trash-2", "ghost", "compact");
        remove.IsEnabled = writable;
        remove.Click += (_, _) => m.RemoveSelection();
        sections.Children.Add(remove);
        return sections;
    }

    private static Control Photo(ShellModel m, MediaElement e, bool writable)
    {
        var s = m.Strings;
        var d = m.Workspace!.Document;
        var item = e.Media is { } id ? d.Library.FirstOrDefault(x => x.Id == id) : null;
        var rows = Ui.V(2);
        rows.Children.Add(Field(s["Field.Rotation"], Number(s["Field.Rotation"], e.Transform.Rotate, -180, 180, 1, v => m.RotateSelection(v - e.Transform.Rotate), writable)));
        var mirror = new ToggleSwitch { IsChecked = e.Transform.MirrorX, OnContent = null, OffContent = null, IsEnabled = writable };
        AutomationProperties.SetName(mirror, s["Field.Mirror"]);
        mirror.IsCheckedChanged += (_, _) => { if (mirror.IsChecked != e.Transform.MirrorX) m.MirrorSelection(); };
        rows.Children.Add(Field(s["Field.Mirror"], mirror));
        var crop = Ui.Button(m.CropMode ? s["CropDone"] : s["CropPhoto"], "crop", "compact");
        crop.IsEnabled = writable && item is not null;
        crop.Click += (_, _) => { m.CropMode = !m.CropMode; m.Refresh(); };
        var resetCrop = Ui.Button(s["ResetCrop"], "rotate-ccw", "ghost", "compact");
        resetCrop.IsEnabled = writable && e.Crop != new Rect(0, 0, 1, 1);
        resetCrop.Click += (_, _) => m.ResetCrop();
        rows.Children.Add(Ui.H(8, crop, resetCrop).Margin(0, 6, 0, 0));

        // Swap: the chapter's photos first, then the library, the current one selected.
        var page = m.OpenPage;
        var chapter = page?.Chapter is { } c ? d.Storyboard.Chapters.FirstOrDefault(x => x.Id == c) : null;
        var choices = (chapter?.Media.Value ?? []).Concat(d.Library.Select(x => x.Id)).Distinct().Select(x => d.Library.First(y => y.Id == x))
            .Select(x => new Choice(x.Id.Value.ToString(), x.Caption ?? x.Name)).Take(300).ToList();
        var swap = new ComboBox { ItemsSource = choices, SelectedItem = choices.FirstOrDefault(x => x.Id == item?.Id.Value.ToString()), MinWidth = 200, MaxWidth = 220, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(Choice.Label)), IsEnabled = writable };
        AutomationProperties.SetName(swap, s["SwapPhoto"]);
        swap.SelectionChanged += (_, _) => { if (swap.SelectedItem is Choice ch && ch.Id != item?.Id.Value.ToString()) m.SwapPhoto(Guid.Parse(ch.Id)); };
        rows.Children.Add(Field(s["SwapPhoto"], swap));

        // The frame of a video or a motion photo.
        var clip = item?.Kind == MediaKind.Video ? item.Duration : item?.Motion?.Duration;
        if (item is not null && clip is { } length && length > Duration.Zero)
        {
            var at = Stills.For(e, item) ?? item.Motion!.Still;
            var slider = new Slider { Minimum = 0, Maximum = length.TotalSeconds, Value = at.TotalSeconds, SmallChange = 1 / (item.FrameRate ?? 25), LargeChange = 1, Width = 200, IsEnabled = writable };
            AutomationProperties.SetName(slider, s["StillFrame"]);
            var label = Ui.Text(s.Format("StillAt", at.TotalSeconds.ToString("0.00", s.Culture)), "caption");
            slider.ValueChanged += (_, ev) => label.Text = s.Format("StillAt", ev.NewValue.ToString("0.00", s.Culture));
            slider.PointerCaptureLost += (_, _) => m.SetStill(Duration.FromMilliseconds((long)(slider.Value * 1000)));
            slider.KeyUp += (_, _) => m.SetStill(Duration.FromMilliseconds((long)(slider.Value * 1000)));
            var reset = Ui.Button(s["StillDefault"], "rotate-ccw", "ghost", "compact");
            reset.Click += (_, _) => m.SetStill(null);
            rows.Children.Add(Ui.V(4, Ui.Text(s["StillFrame"], "label"), slider, Ui.H(8, label, reset)).Margin(0, 8, 0, 0));
        }

        // A 360° picture: the view and its numbers.
        if (item?.Projection.Value == Projection.Equirectangular)
        {
            var view = SphericalViews.For(e, item);
            var mode = ShellViews.Segmented([("Flat", s["View.Flat"], null), ("Panorama", s["View.Panorama"], null), ("Planet", s["View.Planet"], null)], view.Mode.ToString(),
                v => m.SetView(SphericalViews.Default(Enum.Parse<ViewMode>(v), view.Angles)));
            var (min, max) = SphericalViews.FieldOfViewRange(view.Mode);
            rows.Children.Add(Ui.V(4, Ui.Text(s["View360"], "label"), mode,
                Field(s["Field.Yaw"], Number(s["Field.Yaw"], view.Angles.Yaw, -180, 180, 1, v => m.SetView(view with { Angles = view.Angles with { Yaw = v } }), writable)),
                Field(s["Field.Pitch"], Number(s["Field.Pitch"], view.Angles.Pitch, -90, 90, 1, v => m.SetView(view with { Angles = view.Angles with { Pitch = v } }), writable)),
                Field(s["Field.Roll"], Number(s["Field.Roll"], view.Angles.Roll, -180, 180, 1, v => m.SetView(view with { Angles = view.Angles with { Roll = v } }), writable)),
                Field(s["Field.FieldOfView"], Number(s["Field.FieldOfView"], view.FieldOfView, min, max, 1, v => m.SetView(view with { FieldOfView = v }), writable))).Margin(0, 8, 0, 0));
        }
        return Ui.Section(s["Section.Photo"], rows);
    }

    private static Control Text(ShellModel m, TextElement e, bool writable)
    {
        var s = m.Strings;
        var box = new TextBox { Text = e.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, IsEnabled = writable };
        AutomationProperties.SetName(box, s["Field.Text"]);
        box.LostFocus += (_, _) => { if (box.Text != e.Text) m.SetText(box.Text ?? ""); };
        var insert = Ui.Button(s["InsertBinding"], "plus", "compact");
        var menu = new MenuFlyout();
        foreach (var (key, binding) in Bindings)
        {
            var item = new MenuItem { Header = s[key] };
            item.Click += (_, _) => m.SetText((box.Text ?? "") + binding);
            menu.Items.Add(item);
        }
        insert.Flyout = menu;
        insert.IsEnabled = writable;
        // The bindings the text holds, as chips.
        var chips = Ui.Flow(6);
        foreach (var name in Jourfin.Templates.Expressions.Names(e.Text).Distinct()) chips.Children.Add(Ui.Pill(name, "link", "Accent.Soft", "Accent.SoftText"));

        // Bundled first, then the project's font files, then this computer's (a system font gets the substitution note below).
        var (bundled, inProject, onSystem) = m.FontFamilies();
        var entries = new List<object>();
        void Group(string header, IEnumerable<string> names)
        {
            var list = names.ToList();
            if (list.Count == 0) return;
            entries.Add(new ComboBoxItem { Content = Ui.Text(header, "caption"), IsEnabled = false });
            entries.AddRange(list.Select(n => new ComboBoxItem { Content = n, Tag = n }));
        }
        Group(s["FontsBundled"], bundled);
        Group(s["FontsProject"], inProject);
        Group(s["FontsSystem"], onSystem.Contains(e.Style.Font) || bundled.Contains(e.Style.Font) || inProject.Contains(e.Style.Font) ? onSystem : [e.Style.Font, .. onSystem]);
        var font = new ComboBox { ItemsSource = entries, MinWidth = 200, MaxDropDownHeight = 420, IsEnabled = writable };
        font.SelectedItem = entries.OfType<ComboBoxItem>().FirstOrDefault(x => x.Tag as string == e.Style.Font);
        AutomationProperties.SetName(font, s["Field.Font"]);
        font.SelectionChanged += (_, _) => { if (font.SelectedItem is ComboBoxItem { Tag: string family } && family != e.Style.Font) m.SetTextStyle(e.Style with { Font = family }); };
        var addFont = Ui.Button(s["AddFontFile"], "plus", "compact", "ghost");
        addFont.IsEnabled = writable;
        addFont.Click += async (_, _) => { if (await m.AddFontFileAsync() is { } family) m.SetTextStyle(e.Style with { Font = family }); };
        var (_, problem) = FontLibrary.Default.Resolve(e.Style.Font, e.Style.Weight);
        var note = problem is null ? null : Ui.H(6, Ui.Icon("triangle-alert", 14, "Warning"), Ui.Text(s[problem == "font.system" ? "FontSystemNote" : "FontMissingNote"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 280; }));
        var weights = new[] { 400, 500, 600, 700 };
        var weight = new ComboBox { ItemsSource = weights.Select(x => s["Weight." + x]).ToList(), SelectedIndex = Math.Max(0, Array.IndexOf(weights, e.Style.Weight)), MinWidth = 140, IsEnabled = writable };
        AutomationProperties.SetName(weight, s["Field.Weight"]);
        weight.SelectionChanged += (_, _) => { if (weight.SelectedIndex >= 0 && weights[weight.SelectedIndex] != e.Style.Weight) m.SetTextStyle(e.Style with { Weight = weights[weight.SelectedIndex] }); };
        var size = Number(s["Field.Size"], e.Style.SizePt, 4, 200, 0.5, v => m.SetTextStyle(e.Style with { SizePt = v }), writable);
        var align = ShellViews.Segmented([("Start", s["Align.Start"], null), ("Center", s["Align.Center"], null), ("End", s["Align.End"], null)], e.Align.Horizontal.ToString(),
            v => m.SetTextAlign(e.Align with { Horizontal = Enum.Parse<Alignment>(v) }));
        return Ui.Section(s["Section.Text"], Ui.V(8,
            box, Ui.H(8, insert), chips.Children.Count == 0 ? null : chips,
            Field(s["Field.Font"], Ui.V(4, font, addFont)), note,
            Field(s["Field.Weight"], weight),
            Field(s["Field.Size"] + " (pt)", size),
            Field(s["Field.Align"], align)));
    }

    private static Control Map(ShellModel m, MapElement e, bool writable)
    {
        var s = m.Strings;
        var styles = m.Templates.All("map-style").Select(t => t.Id).Where(id => !MapElement.EditorOnlyStyles.Contains(id)).ToList();
        var style = new ComboBox { ItemsSource = styles, SelectedItem = e.Style, MinWidth = 200, IsEnabled = writable };
        AutomationProperties.SetName(style, s["Field.MapStyle"]);
        style.SelectionChanged += async (_, _) =>
        {
            if (style.SelectedItem is not string id || id == e.Style) return;
            // A street map needs tiles from a server: asked first, naming it; declined keeps the style it had.
            if (m.Templates.MapStyle(id) is { Vector.Count: > 0 } && !m.OutputMapEnabled && !await m.TurnOnOutputMapAsync())
            {
                style.SelectedItem = e.Style;
                return;
            }
            m.SetMap(x => x with { Style = id });
        };
        var layers = Ui.V(4);
        foreach (var layer in new[] { "land", "borders", "track", "legs", "media_markers", "place_labels", "attribution" })
        {
            var on = e.Layers.Count == 0 || e.Layers.Contains(layer);
            var toggle = new CheckBox { Content = s["Layer." + layer], IsChecked = on, IsEnabled = writable && layer != "attribution" };
            toggle.IsCheckedChanged += (_, _) =>
            {
                var current = e.Layers.Count == 0 ? ["land", "borders", "track", "legs", "media_markers", "place_labels", "attribution"] : e.Layers.ToList();
                var next = toggle.IsChecked == true ? current.Append(layer).Distinct() : current.Where(x => x != layer);
                m.SetMap(x => x with { Layers = next.ToValueList() });
            };
            layers.Children.Add(toggle);
        }
        var auto = new ToggleSwitch { IsChecked = e.Region.Auto, OnContent = null, OffContent = null, IsEnabled = writable };
        AutomationProperties.SetName(auto, s["Field.RegionAuto"]);
        auto.IsCheckedChanged += (_, _) => m.SetMap(x => x with { Region = x.Region with { Auto = auto.IsChecked == true } });
        // The tilted view (TRACKS.md §5.3): direction, tilt and how much the track's elevation is lifted.
        var view = e.View ?? new MapPerspective(MapViewMode.Top);
        var tiltedOn = view.Mode == MapViewMode.Tilted;
        var tilted = new ToggleSwitch { IsChecked = tiltedOn, OnContent = null, OffContent = null, IsEnabled = writable };
        AutomationProperties.SetName(tilted, s["Field.Tilted"]);
        tilted.IsCheckedChanged += (_, _) => m.SetMap(x => x with { View = tilted.IsChecked == true ? (x.View ?? new MapPerspective(MapViewMode.Tilted)) with { Mode = MapViewMode.Tilted } : null });
        void Set(Func<MapPerspective, MapPerspective> change) => m.SetMap(x => x with { View = change(x.View ?? new MapPerspective(MapViewMode.Tilted)) });
        var curtain = new ToggleSwitch { IsChecked = view.Curtain, OnContent = null, OffContent = null, IsEnabled = writable };
        AutomationProperties.SetName(curtain, s["Field.Curtain"]);
        curtain.IsCheckedChanged += (_, _) => Set(v => v with { Curtain = curtain.IsChecked == true });
        var tiltControls = Ui.V(8,
            Field(s["Field.Bearing"] + " (°)", Number(s["Field.Bearing"], view.Bearing, 0, 359, 15, v => Set(x => x with { Bearing = v }), writable)),
            Field(s["Field.Pitch"] + " (°)", Number(s["Field.Pitch"], view.Pitch, 0, MapPerspective.MaxPitch, 5, v => Set(x => x with { Pitch = v }), writable)),
            Field(s["Field.Lift"], Number(s["Field.Lift"], view.Lift, 0, 10, 0.5, v => Set(x => x with { Lift = v }), writable)),
            Field(s["Field.Curtain"], curtain));
        tiltControls.IsVisible = tiltedOn;
        return Ui.Section(s["Section.Map"], Ui.V(8, Field(s["Field.MapStyle"], style), Field(s["Field.RegionAuto"], auto), Field(s["Field.Tilted"], tilted), tiltControls,
            Ui.Text(s["Field.Layers"], "label"), layers,
            Ui.Text(s["AttributionAlways"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)));
    }
}
