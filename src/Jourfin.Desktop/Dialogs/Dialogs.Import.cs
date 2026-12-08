using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Jourfin.Application.Media;
using Jourfin.Geo;
using Jourfin.UI;
using NodaTime;

namespace Jourfin.Desktop;

/// <summary>The import browser (T07, mockup Import): filters on the left, what the sources have on the right.</summary>
public sealed partial class Dialogs
{
    private const int Shown = 240;

    /// <inheritdoc />
    public async Task<bool> ImportBrowserAsync(ImportBrowser browser)
    {
        var s = S;
        var project = model.Workspace!.Document;
        using var stop = new CancellationTokenSource();
        var import = Action("ImportSelected", true, "download");
        var cancel = Action("Cancel");
        var status = Ui.Text(s["CatalogScanning"], "muted");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 4, MinHeight = 4, IsIndeterminate = true };
        var grid = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        var more = Ui.Text("", "caption");

        // Filters.
        var suggested = new ToggleSwitch { IsChecked = browser.Suggested, OnContent = null, OffContent = null, IsVisible = project.TripSnapshots.Count > 0 };
        AutomationProperties.SetName(suggested, s["SuggestedForTrip"]);
        var from = new CalendarDatePicker { SelectedDate = browser.Filter.From?.ToDateTimeUnspecified(), Width = 200 };
        var to = new CalendarDatePicker { SelectedDate = browser.Filter.To?.ToDateTimeUnspecified(), Width = 200 };
        AutomationProperties.SetName(from, s["RangeFrom"]);
        AutomationProperties.SetName(to, s["RangeTo"]);
        var places = new List<Choice> { new("", s["Anywhere"]) };
        if (project.TripSnapshots.Count > 0) places.Add(new Choice("trip", s["NearTripPlaces"]));
        places.AddRange(project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null).DistinctBy(p => p.Name)
            .Select(p => new Choice(p.Latitude!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + p.Longitude!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), p.Name)));
        var place = new ComboBox { ItemsSource = places, SelectedIndex = browser.Filter.Places is null ? 0 : 1, Width = 200, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(Choice.Label)) };
        AutomationProperties.SetName(place, s["Place"]);
        var radius = new NumericUpDown { Value = 25, Minimum = 1, Maximum = 500, Increment = 5, FormatString = "0", Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(radius, s["RadiusKm"]);
        ComboBox Combo(string name, List<Choice> choices)
        {
            var c = new ComboBox { ItemsSource = choices, SelectedIndex = 0, Width = 200, DisplayMemberBinding = new Avalonia.Data.Binding(nameof(Choice.Label)) };
            AutomationProperties.SetName(c, name);
            return c;
        }
        var camera = Combo(s["Camera"], [new("", s["AllCameras"])]);
        var source = Combo(s["Source"], [new("", s["AllSources"]), .. browser.Sources.Select(x => new Choice(x.Id.Value.ToString(), x.Name))]);
        if (browser.Filter.Source is { } only) source.SelectedIndex = browser.Sources.ToList().FindIndex(x => x.Id.Value == only) + 1;
        var kind = Combo(s["Kind"], [new("", s["PhotosAndVideos"]), new("photos", s["PhotosOnly"]), new("videos", s["VideosOnly"])]);
        var rating = Combo(s["Rating"], [new("", s["AnyRating"]), new("fav", s["FavoritesOnly"]), .. Enumerable.Range(1, 5).Select(n => new Choice(n.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Format("StarsOrMore", n) ?? ""))]);
        var order = Combo(s["Order"], [new("best", s["BestFirst"]), new("time", s["ByTime"])]);
        order.SelectedIndex = browser.BestFirst ? 0 : 1;

        // A place by clicking the map: where the catalogue's photos are, as dots; Enter or Space picks the centre.
        var pickMap = new MapView { Height = 150, Crosshair = true, FitPadding = 10, FitMinimumDegrees = 0.05 };
        AutomationProperties.SetName(pickMap, s["PickPlaceOnMap"]);
        void MapContent()
        {
            var dots = browser.All.Where(i => i.Latitude is not null && i.Longitude is not null).Select(i => new GeoPoint(i.Latitude!.Value, i.Longitude!.Value)).ToList();
            var tripPlaces = project.TripSnapshots.SelectMany(t => t.Places).Where(p => p.Latitude is not null).Select(p => new GeoPoint(p.Latitude!.Value, p.Longitude!.Value));
            pickMap.Markers = [.. dots.Take(2000).Select(d => new Jourfin.Rendering.Maps.MapMarker(d, false))];
            pickMap.Content = Jourfin.Geo.GeoBounds.Of(dots.Count > 0 ? dots : tripPlaces) ?? new Jourfin.Geo.GeoBounds(-50, -170, 72, 190);
            pickMap.Fit();
        }
        pickMap.Clicked += (_, click) =>
        {
            var id = click.At.Latitude.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture) + "|" + click.At.Longitude.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
            places.RemoveAll(c => c.Id.StartsWith("map:", StringComparison.Ordinal));
            var picked = new Choice("map:" + id, s.Format("PickedOnMap", click.At.Latitude.ToString("0.###", s.Culture), click.At.Longitude.ToString("0.###", s.Culture)));
            places.Add(picked);
            place.ItemsSource = null;
            place.ItemsSource = places;
            place.SelectedItem = picked;
        };
        var hide = new ToggleSwitch { IsChecked = browser.Filter.HideImported, OnContent = null, OffContent = null };
        AutomationProperties.SetName(hide, s["HideImported"]);

        // Until the dialog is shown, controls settling their values are not changes of the person's.
        var busy = true;
        CatalogFilter Read()
        {
            LocalDate? Day(DateTime? d) => d is { } x ? LocalDate.FromDateTime(x) : null;
            IReadOnlyList<(GeoPoint, double)>? near = null;
            var km = (double)(radius.Value ?? 25);
            if (place.SelectedItem is Choice { Id: "trip" }) near = CatalogFilter.ForTrips(project).Places?.Select(p => (p.At, km)).ToList();
            else if (place.SelectedItem is Choice { Id: { Length: > 0 } id })
            {
                var parts = (id.StartsWith("map:", StringComparison.Ordinal) ? id[4..] : id).Split('|');
                near = [(new GeoPoint(double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)), km)];
            }
            return new CatalogFilter(Day(from.SelectedDate), Day(to.SelectedDate), near,
                camera.SelectedItem is Choice { Id: { Length: > 0 } cam } ? cam : null,
                source.SelectedItem is Choice { Id: { Length: > 0 } src } ? Guid.Parse(src) : null,
                kind.SelectedItem is Choice { Id: "photos" } ? false : kind.SelectedItem is Choice { Id: "videos" } ? true : null,
                hide.IsChecked == true,
                rating.SelectedItem is Choice { Id: { Length: 1 } n } ? int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) : null,
                rating.SelectedItem is Choice { Id: "fav" });
        }

        void Show()
        {
            grid.Children.Clear();
            foreach (var item in browser.Matching.Take(Shown)) grid.Children.Add(Tile(browser, item, Update));
            more.Text = browser.Matching.Count > Shown ? s.Format("AndMorePhotos", browser.Matching.Count - Shown) : "";
            Update();
        }
        void Update()
        {
            status.Text = s.Format("CatalogCounts", browser.Matching.Count, browser.All.Count, browser.Chosen.Count);
            import.IsEnabled = browser.Chosen.Count > 0;
            AutomationProperties.SetName(import, s.Format("ImportCount", browser.Chosen.Count));
            import.Content = Ui.Text(s.Format("ImportCount", browser.Chosen.Count)).Also(t => t.FontWeight = FontWeight.SemiBold);
            var cameras = browser.Cameras;
            if (camera.ItemsSource is List<Choice> list && list.Count - 1 != cameras.Count)
            {
                var keep = (camera.SelectedItem as Choice)?.Id;
                camera.ItemsSource = new List<Choice> { new("", s["AllCameras"]) }.Concat(cameras.Select(c => new Choice(c, c))).ToList();
                camera.SelectedItem = ((List<Choice>)camera.ItemsSource).FirstOrDefault(c => c.Id == keep) ?? ((List<Choice>)camera.ItemsSource)[0];
            }
        }
        void Changed(bool fromSuggested = false)
        {
            if (busy) return;
            busy = true;
            if (fromSuggested && suggested.IsChecked == true)
            {
                var trip = browser.TripFilter;
                from.SelectedDate = trip.From?.ToDateTimeUnspecified();
                to.SelectedDate = trip.To?.ToDateTimeUnspecified();
                place.SelectedIndex = trip.Places is null ? 0 : 1;
                radius.Value = 25;
                hide.IsChecked = true;
            }
            else if (!fromSuggested)
            {
                // Still the trip's filter (as when controls settle after opening): the switch stays on.
                var trip = browser.TripFilter;
                var now = Read();
                var same = now.From == trip.From && now.To == trip.To && place.SelectedIndex == (trip.Places is null ? 0 : 1) && (double)(radius.Value ?? 25) == 25
                    && now.Camera is null && now.Videos is null && now.HideImported && now.Source == trip.Source && now.MinRating is null && !now.Favorites;
                if (!same) suggested.IsChecked = false;
            }
            busy = false;
            browser.BestFirst = order.SelectedIndex == 0;
            var before = browser.Filter;
            browser.Apply(Read(), suggested.IsChecked == true);
            // A server is asked again when the dates change; folders are filtered here.
            if (browser.HasServer && (before.From != browser.Filter.From || before.To != browser.Filter.To)) _ = Rescan();
            else Show();
        }
        async Task Rescan()
        {
            bar.IsVisible = true;
            bar.IsIndeterminate = true;
            status.Text = s["CatalogAsking"];
            try
            {
                await browser.ScanAsync(null, stop.Token);
            }
            catch (OperationCanceledException)
            {
            }
            bar.IsVisible = false;
            Problems();
            Show();
        }
        var problems = Ui.V(4);
        void Problems()
        {
            problems.Children.Clear();
            foreach (var key in browser.Problems.Distinct()) problems.Children.Add(Ui.H(6, Ui.Icon("triangle-alert", 14, "Warning"), Ui.Text(s[key], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 190; })));
        }
        var albums = Ui.V(4);
        void Albums()
        {
            albums.Children.Clear();
            foreach (var (sourceId, list) in browser.Albums)
            {
                if (browser.Albums.Count > 1) albums.Children.Add(Ui.Text(browser.Sources.First(x => x.Id.Value == sourceId).Name ?? "Immich", "label"));
                foreach (var album in list)
                {
                    var box = new CheckBox { Content = Ui.Text(s.Format("AlbumCount", album.Name, album.Count)).Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 170; }), IsChecked = browser.ChosenAlbums.Contains(album.Id) };
                    AutomationProperties.SetName(box, album.Name);
                    box.IsCheckedChanged += (_, _) =>
                    {
                        if (box.IsChecked == true) browser.ChosenAlbums.Add(album.Id);
                        else browser.ChosenAlbums.Remove(album.Id);
                        _ = Rescan();
                    };
                    albums.Children.Add(box);
                }
            }
            if (albums.Children.Count > 0) albums.Children.Insert(0, Ui.Text(s["AlbumsHint"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 190; }));
        }
        suggested.IsCheckedChanged += (_, _) => Changed(fromSuggested: true);
        from.SelectedDateChanged += (_, _) => Changed();
        to.SelectedDateChanged += (_, _) => Changed();
        place.SelectionChanged += (_, _) => Changed();
        radius.ValueChanged += (_, _) => Changed();
        camera.SelectionChanged += (_, _) => Changed();
        source.SelectionChanged += (_, _) => Changed();
        kind.SelectionChanged += (_, _) => Changed();
        hide.IsCheckedChanged += (_, _) => Changed();
        rating.SelectionChanged += (_, _) => Changed();
        order.SelectionChanged += (_, _) => Changed();

        var all = Ui.Button(s["SelectAllMatching"], "check", "compact");
        all.Click += (_, _) => { foreach (var i in browser.Matching.Where(i => !browser.Imported(i))) browser.Chosen.Add((i.Source, i.Ref)); Show(); };
        var none = Ui.Button(s["SelectNone"], "x", "compact", "ghost");
        none.Click += (_, _) => { browser.Chosen.Clear(); Show(); };

        var filters = Ui.V(10,
            project.TripSnapshots.Count > 0 ? Ui.Columns("*,Auto", Ui.V(2, Ui.Text(s["SuggestedForTrip"], "title"), Ui.Text(s["SuggestedForTripHint"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 170; })), suggested) : null,
            problems,
            browser.HasServer ? Ui.Field(s["Albums"], albums) : null,
            Ui.Field(s["RangeFrom"], from), Ui.Field(s["RangeTo"], to),
            Ui.Field(s["Place"], Ui.V(6, place, new Border { Child = pickMap, CornerRadius = new CornerRadius(6), ClipToBounds = true, Width = 200, HorizontalAlignment = HorizontalAlignment.Left }, Ui.Text(s["PickPlaceHint"], "caption").Also(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = 200; }))),
            Ui.Field(s["RadiusKm"], radius),
            Ui.Field(s["Rating"], rating), Ui.Field(s["Order"], order),
            Ui.Field(s["Camera"], camera), Ui.Field(s["Source"], source), Ui.Field(s["Kind"], kind),
            Ui.Columns("*,Auto", Ui.Text(s["HideImported"]), hide));
        var right = Ui.V(10, Ui.Columns("*,Auto", Ui.V(4, status, bar), Ui.H(6, all, none)),
            new ScrollViewer { Content = Ui.V(8, grid, more), Height = 440, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var body = Ui.V(14,
            Ui.Columns("220,*", new ScrollViewer { Content = filters, Height = 490 }, right.Margin(18, 0, 0, 0)),
            Ui.H(8, Ui.Icon("shield", 16, "Success"), Ui.Text(s["BrowsePrivacy"], "caption").Also(t => t.TextWrapping = TextWrapping.Wrap)),
            Footer(cancel, import));
        var sheet = new DialogSheet(s["ImportBrowserTitle"], body, 1000, s["ImportBrowserSubtitle"]);
        import.Click += (_, _) => sheet.Close(true);
        cancel.Click += (_, _) => sheet.Close(false);
        sheet.Opened += async (_, _) =>
        {
            busy = false;
            var progress = new Progress<ImportProgress>(p =>
            {
                bar.IsIndeterminate = false;
                bar.Value = p.Total == 0 ? 1 : (double)p.Done / p.Total;
                status.Text = s.Format("CatalogReading", p.Done, p.Total);
            });
            try
            {
                await browser.ScanAsync(progress, stop.Token);
            }
            catch (OperationCanceledException)
            {
            }
            bar.IsVisible = false;
            MapContent();
            Albums();
            Problems();
            Show();
        };
        var result = await sheet.ShowDialog<bool>(owner);
        await stop.CancelAsync();
        return result;
    }

    private Control Tile(ImportBrowser browser, CatalogItem item, Action changed)
    {
        var s = S;
        const double size = 96;
        var image = new Image { Source = browser.Thumbnail(item), Stretch = Stretch.UniformToFill, Width = size, Height = size };
        if (image.Source is null) browser.Thumbnail(item, bitmap => image.Source = bitmap);
        var imported = browser.Imported(item);
        var key = (item.Source, item.Ref);
        var check = new Border
        {
            Child = Ui.Icon(imported ? "library" : "check", 12, "Text.OnAccent"),
            Padding = new Thickness(3),
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(5),
        }.Res(Border.BackgroundProperty, imported ? "Text.Subtle" : "Accent");
        check.IsVisible = imported || browser.Chosen.Contains(key);
        var face = new Panel { Width = size, Height = size, Children = { new Border().Res(Border.BackgroundProperty, "Bg.Subtle"), item.IsVideo ? Ui.Icon("video", 24, "Text.Subtle") : image, check } };
        var when = item.Taken is { } t ? t.ToDateTimeOffset().ToLocalTime().ToString("d MMM yyyy", s.Culture) : item.Wall is { } w ? w.ToString("d MMM yyyy", s.Culture) : s["NoTime"];
        var tile = new ToggleButton { Padding = new Thickness(0), Content = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = face }, IsChecked = browser.Chosen.Contains(key), IsEnabled = !imported }.Classed("tile");
        var stars = item.Favorite ? s["Favorite"] : item.Rating is > 0 and var r ? s.Format("StarsCount", r) : null;
        var why = browser.Reasons.TryGetValue(key, out var reasons) ? string.Join(", ", reasons.Select(x => s[x])) : null;
        var name = string.Join(", ", new[] { item.Name, when, item.Camera, stars, why, imported ? s["AlreadyInLibrary"] : null }.OfType<string>());
        AutomationProperties.SetName(tile, name);
        ToolTip.SetTip(tile, name);
        tile.IsCheckedChanged += (_, _) =>
        {
            if (tile.IsChecked == true) browser.Chosen.Add(key);
            else browser.Chosen.Remove(key);
            check.IsVisible = tile.IsChecked == true;
            changed();
        };
        return tile;
    }
}
