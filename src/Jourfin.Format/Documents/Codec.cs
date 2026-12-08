using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Yaml;
using static Jourfin.Format.Yaml.Scalars;

namespace Jourfin.Format.Documents;

/// <summary>
/// The YAML form of every document of the format, in both directions. Keys are written in schema order,
/// defaults are left out, and unknown fields go back where they were read (PROJECT_FORMAT.md §3, §7).
/// </summary>
internal static class Codec
{
    // ---- manifest (jourfin.yaml) ----

    public static UnknownMapping WriteManifest(Project p) => new Writer()
        .Typed("format", p.Manifest.Format)
        .Text("created_with", p.Manifest.CreatedWith)
        .Typed("id", Id(p.Id))
        .Text("title", p.Title)
        .Typed("created", Str(p.Manifest.Created))
        .Typed("modified", Str(p.Manifest.Modified))
        .Typed("mode", Name(p.Mode))
        .Texts("features", p.Manifest.Features)
        .Rest(p.Manifest.Extensions)
        .Build();

    public static (Manifest Manifest, Id<Project> Id, string Title, StorageMode Mode) ReadManifest(UnknownMapping root)
    {
        var f = new Fields(root, "jourfin.yaml");
        var manifest = new Manifest
        {
            Format = f.Text("format"),
            CreatedWith = f.Text("created_with"),
            Created = f.Parse("created", ParseInstant),
            Modified = f.Parse("modified", ParseInstant),
            Features = f.Texts("features"),
        };
        var id = f.Parse("id", ParseId<Project>);
        var title = f.Text("title");
        var mode = f.Parse("mode", ParseEnum<StorageMode>);
        return (manifest with { Extensions = f.Rest() }, id, title, mode);
    }

    // ---- project.yaml ----

    public static UnknownMapping WriteProject(Project p) => new Writer()
        .Typed("id", Id(p.Id))
        .Typed("type", "project")
        .Text("title", p.Title)
        .Text("language", p.Language)
        .List("trips", p.Trips, t => WriteTrip(t).Build())
        .List("sources", p.Sources, s => WriteSource(s).Build())
        .List("clocks", p.Clocks, c => WriteClock(c).Build())
        .Texts("declined_tracks", p.DeclinedTracks)
        .List("themes", p.Themes, t => new Writer().Typed("id", Id(t.Id)).Typed("type", "theme").Text("name", t.Name).Text("template", t.Template).Rest(t.Extensions).Build())
        .List("fonts", p.Fonts, f => new Writer().Typed("id", Id(f.Id)).Typed("type", "font").Text("family", f.Family).Text("style", f.Style)
            .Text("license", f.License).Typed("origin", Name(f.Origin)).FlowMap("file", Hash(f.File)).Rest(f.Extensions).Build())
        .List("outputs", p.Productions, x => YamlTree.Typed(Id(x.Id)), flow: true)
        .Map("privacy", p.Privacy == PrivacySettings.Default ? null : new Writer()
            .List("hide_places", p.Privacy.HidePlaces, g => YamlTree.Typed(g.ToString("D")), flow: true)
            .Int("round_coordinates_to_m", p.Privacy.RoundCoordinatesToMetres, skip: 0))
        .Rest(p.Extensions)
        .Build();

    /// <summary>The project document, and the order of the productions by id.</summary>
    public static (Project Project, List<Guid> Outputs) ReadProject(UnknownMapping root, Project start)
    {
        var f = new Fields(root, "project.yaml");
        f.Node("type");
        var privacy = f.OptMap("privacy");
        var project = start with
        {
            Id = f.Parse("id", ParseId<Project>),
            Title = f.Text("title"),
            Language = f.OptText("language") ?? "en",
            Trips = f.List("trips", ReadTrip),
            Sources = f.List("sources", ReadSource),
            Clocks = f.List("clocks", ReadClock),
            DeclinedTracks = f.Texts("declined_tracks"),
            Themes = f.List("themes", t =>
            {
                t.Node("type");
                return new Theme { Id = t.Parse("id", ParseId<Theme>), Name = t.Text("name"), Template = t.OptText("template"), Extensions = t.Rest() };
            }),
            Fonts = f.List("fonts", t =>
            {
                t.Node("type");
                return new FontFile
                {
                    Id = t.Parse("id", ParseId<FontFile>),
                    Family = t.Text("family"),
                    Style = t.Text("style"),
                    License = t.OptText("license"),
                    Origin = t.Parse("origin", ParseEnum<FontOrigin>),
                    File = ReadHash(t.Map("file")),
                    Extensions = t.Rest(),
                };
            }),
            Privacy = privacy is null ? PrivacySettings.Default : new PrivacySettings(privacy.Parsed("hide_places", ParseGuid), privacy.Int("round_coordinates_to_m", 0)),
        };
        var outputs = f.Parsed("outputs", ParseGuid).ToList();
        return (project with { Extensions = f.Rest() }, outputs);
    }

    private static Writer WriteTrip(TripLink t) => new Writer()
        .Typed("id", Id(t.Id)).Typed("type", "trip").Text("path", t.Path).Text("remote", t.Remote).Text("commit", t.Commit).Text("variant", t.Variant)
        .Typed("imported", t.Imported is { } i ? Str(i) : null).Bool("unsaved", t.Unsaved)
        .Typed("follow", t.Follow == TripFollow.Versions ? null : Name(t.Follow)).Rest(t.Extensions);

    private static TripLink ReadTrip(Fields f)
    {
        f.Node("type");
        return new TripLink
        {
            Id = f.Parse("id", ParseId<TripLink>),
            Path = f.Text("path"),
            Remote = f.OptText("remote"),
            Commit = f.OptText("commit"),
            Variant = f.OptText("variant"),
            Imported = f.OptParse("imported", ParseInstant),
            Unsaved = f.Bool("unsaved", false),
            Follow = f.OptParse("follow", ParseEnum<TripFollow>) ?? TripFollow.Versions,
            Extensions = f.Rest(),
        };
    }

    private static Writer WriteSource(MediaSource s) => new Writer()
        .Typed("id", Id(s.Id)).Typed("type", "source").Text("kind", s.Kind.Value).Text("name", s.Name).Text("root", s.Root)
        .Texts("include", s.Include).Text("server", s.Server).Text("album", s.Album).Rest(s.Extensions);

    private static MediaSource ReadSource(Fields f)
    {
        f.Node("type");
        return new MediaSource
        {
            Id = f.Parse("id", ParseId<MediaSource>),
            Kind = new SourceKind(f.Text("kind")),
            Name = f.OptText("name"),
            Root = f.OptText("root"),
            Include = f.Texts("include"),
            Server = f.OptText("server"),
            Album = f.OptText("album"),
            Extensions = f.Rest(),
        };
    }

    private static Writer WriteClock(ClockOffset c) => new Writer()
        .Typed("id", Id(c.Id)).Typed("type", "clock").Text("camera", c.Camera).Typed("offset", Str(c.Offset)).Text("zone", c.Zone)
        .Typed("basis", Name(c.Basis))
        .Map("anchor", c.Anchor is { } a ? new Writer().Typed("media", Id(a.Media)).Typed("track_point_time", Str(a.TrackPointTime)) : null)
        .Typed("residual", c.Residual is { } r ? Str(r) : null).Typed("drift", c.Drift is { } d ? Str(d) : null)
        .Typed("reference", c.Reference is { } w ? Str(w) : null)
        .List("anchors", c.Anchors, a => new Writer().Typed("media", Id(a.Media)).Typed("at", a.At is { } at ? Str(at) : null).Typed("item", a.Item?.ToString("D")).Build())
        .Rest(c.Extensions);

    private static ClockOffset ReadClock(Fields f)
    {
        f.Node("type");
        var anchor = f.OptMap("anchor");
        return new ClockOffset
        {
            Id = f.Parse("id", ParseId<ClockOffset>),
            Camera = f.Text("camera"),
            Offset = f.Parse("offset", ParseDuration),
            Zone = f.OptText("zone"),
            Basis = f.Parse("basis", ParseEnum<ClockBasis>),
            Anchor = anchor is null ? null : new ClockAnchor(anchor.Parse("media", ParseId<MediaItem>), anchor.Parse("track_point_time", ParseInstant)),
            Residual = f.OptParse("residual", ParseDuration),
            Drift = f.OptParse("drift", ParseDuration),
            Reference = f.OptParse("reference", ParseLocalDateTime),
            Anchors = f.List("anchors", a => new PhotoAnchor(a.Parse("media", ParseId<MediaItem>), a.OptParse("at", ParseInstant), a.OptParse("item", ParseGuid))),
            Extensions = f.Rest(),
        };
    }

    // ---- media.yaml ----

    public static UnknownMapping WriteLibrary(Project p) => new Writer()
        .Typed("type", "library")
        .List("items", p.Library, m => WriteMedia(m).Build(), keepEmpty: true)
        .Rest(p.LibraryExtensions)
        .Build();

    public static (ValueList<MediaItem> Items, Extensions Extensions) ReadLibrary(UnknownMapping root)
    {
        var f = new Fields(root, "media.yaml");
        f.Node("type");
        var items = f.List("items", ReadMedia);
        return (items, f.Rest());
    }

    private static Writer WriteMedia(MediaItem m) => new Writer()
        .Typed("id", Id(m.Id)).Typed("type", "media").Typed("kind", Name(m.Kind)).FlowMap("hash", Hash(m.Hash))
        .Typed("stored", m.Stored == StoredForm.Original ? null : Name(m.Stored))
        .Text("name", m.Name).Text("media_type", m.MediaType).Typed("source", Id(m.Source)).Text("source_ref", m.SourceRef)
        .Int("width", m.Width, skip: 0).Int("height", m.Height, skip: 0)
        .Typed("duration", m.Duration is { } d ? Str(d) : null).Number("frame_rate", m.FrameRate).Bool("audio", m.Audio)
        .Suggestible("projection", m.Projection, v => YamlTree.Typed(Name(v)), Projection.Flat)
        .FlowMap("initial_view", m.InitialView is { } v ? Angles(v) : null)
        .Map("motion", m.Motion is { } c ? new Writer().FlowMap("hash", Hash(c.Hash)).Text("media_type", c.MediaType).Typed("duration", Str(c.Duration)).Typed("still", Str(c.Still)) : null)
        .Text("camera", m.Camera)
        .Map("taken", m.Taken is { } t ? new Writer()
            .Typed("wall", t.Wall is { } w ? Str(w) : null).Typed("clock", t.Clock is { } k ? Id(k) : null)
            .Typed("instant", t.Instant is { } i ? Str(i) : null).Typed("confidence", Name(t.Confidence)).Typed("basis", Name(t.Basis))
            .Typed("offset", t.Recorded is { } o ? Str(o) : null) : null)
        .Map("position", m.Position is { } p ? new Writer()
            .Number("latitude", p.Latitude).Number("longitude", p.Longitude).Number("altitude", p.Altitude)
            .Typed("provenance", Name(p.Provenance)).Typed("from", p.From?.ToString("D")).Number("accuracy_m", p.AccuracyMetres) : null)
        // The device's own fix, present only while the position is something else, so most files do not change.
        .Map("gps", m.Gps is { } g ? new Writer()
            .Number("latitude", g.Latitude).Number("longitude", g.Longitude).Number("altitude", g.Altitude).Number("accuracy_m", g.AccuracyMetres) : null)
        .Int("rating", m.Rating, skip: 0).Texts("tags", m.Tags).Text("caption", m.Caption).Text("alt", m.Alt)
        .List("people", m.People, g => YamlTree.Typed(g.ToString("D")), flow: true)
        .Rest(m.Extensions);

    private static TimelinePosition? ReadPosition(Fields? position) => position is null ? null : new TimelinePosition(
        position.Parse("latitude", ParseDouble),
        position.Parse("longitude", ParseDouble),
        position.OptParse("altitude", ParseDouble),
        position.OptParse("provenance", ParseEnum<Provenance>) ?? Provenance.Manual,
        position.Number("accuracy_m", 0),
        position.OptParse("from", ParseGuid));

    private static MediaItem ReadMedia(Fields f)
    {
        f.Node("type");
        var taken = f.OptMap("taken");
        var position = f.OptMap("position");
        var gps = f.OptMap("gps");
        var motion = f.OptMap("motion");
        var view = f.OptMap("initial_view");
        return new MediaItem
        {
            Id = f.Parse("id", ParseId<MediaItem>),
            Kind = f.Parse("kind", ParseEnum<MediaKind>),
            Hash = ReadHash(f.Map("hash")),
            Stored = f.OptParse("stored", ParseEnum<StoredForm>) ?? StoredForm.Original,
            Name = f.Text("name"),
            MediaType = f.Text("media_type"),
            Source = f.Parse("source", ParseId<MediaSource>),
            SourceRef = f.OptText("source_ref"),
            Width = f.Int("width", 0),
            Height = f.Int("height", 0),
            Duration = f.OptParse("duration", ParseDuration),
            FrameRate = f.OptParse("frame_rate", ParseDouble),
            Audio = f.Bool("audio", false),
            Projection = f.Suggestible("projection", (_, _, n) => ParseEnum<Projection>(Scalar(n)), Projection.Flat)!,
            InitialView = view is null ? null : ReadAngles(view),
            Motion = motion is null ? null : new MotionClip(ReadHash(motion.Map("hash")), motion.Text("media_type"), motion.Parse("duration", ParseDuration), motion.Parse("still", ParseDuration)),
            Camera = f.OptText("camera"),
            Taken = taken is null ? null : new CaptureTime(
                taken.OptParse("wall", ParseLocalDateTime),
                taken.OptParse("clock", ParseId<ClockOffset>),
                taken.OptParse("instant", ParseInstant),
                taken.Parse("confidence", ParseEnum<TimeConfidence>),
                taken.Parse("basis", ParseEnum<TimeBasis>),
                taken.OptParse("offset", ParseOffset)),
            Position = ReadPosition(position),
            Gps = gps is null ? null : new TimelinePosition(
                gps.Parse("latitude", ParseDouble), gps.Parse("longitude", ParseDouble), gps.OptParse("altitude", ParseDouble), Provenance.Measured, gps.Number("accuracy_m", 0)),
            Rating = f.Int("rating", 0),
            Tags = f.Texts("tags"),
            Caption = f.OptText("caption"),
            Alt = f.OptText("alt"),
            People = f.Parsed("people", ParseGuid),
            Extensions = f.Rest(),
        };
    }

    // ---- tracks/<id>.yaml ----

    // ---- document/recordings/<id>.yaml ----

    public static UnknownMapping WriteRecording(Recording r)
    {
        var w = new Writer()
            .Typed("id", Id(r.Id)).Typed("type", "recording").Text("name", r.Name).Text("device", r.Device).Text("source_name", r.SourceName)
            .Text("source_format", r.SourceFormat)
            .FlowMap("range", r.Range is { } range ? new Writer().Typed("from", Str(range.From)).Typed("to", Str(range.To)) : null)
            .List("origins", r.Origins, o => new Writer().Text("kind", o.Kind).Text("name", o.Name).Typed("trip", o.Trip is { } t ? Id(t) : null)
                .Typed("item", o.Item?.ToString("D")).Text("file", o.File).Bool("gone", o.Gone).Build() with
            { Flow = true })
            .Suggestible("reference_only", r.ReferenceOnly, v => YamlTree.Typed(v ? "true" : "false"), false)
            .Typed("same_as", r.SameAs is { } same ? Id(same) : null);
        if (r.JoinGroup.Value is not null || r.JoinGroup.Suggestion is not null || r.JoinGroup.IsOverridden)
        {
            w.Suggestible("join_group", r.JoinGroup, v => v is { } g ? YamlTree.Typed(g.ToString("D")) : new UnknownScalar(null), null);
        }
        return w.Number("accuracy_m", r.Accuracy)
            .FlowMap("original", r.Original is { } original ? Hash(original) : null)
            .List("segments", r.Segments, g => new Writer().List("points", g.Points, Point, keepEmpty: true).Build())
            .List("markers", r.Markers, m => new Writer().Text("name", m.Name).Number("latitude", m.Latitude).Number("longitude", m.Longitude)
                .Typed("time", m.Time is { } t ? Str(t) : null).Build() with
            { Flow = true })
            .List("activities", r.Activities, a => new Writer().Typed("from", Str(a.From)).Typed("to", Str(a.To)).Text("kind", a.Kind).Build() with { Flow = true })
            .Rest(r.Extensions)
            .Build();
    }

    public static Recording ReadRecording(UnknownMapping root, string path)
    {
        var f = new Fields(root, path);
        f.Node("type");
        var range = f.OptMap("range");
        return new Recording
        {
            Id = f.Parse("id", ParseId<Recording>),
            Name = f.Text("name"),
            Device = f.OptText("device"),
            SourceName = f.OptText("source_name"),
            SourceFormat = f.Text("source_format"),
            Range = range is null ? null : new TimeRange(range.Parse("from", ParseInstant), range.Parse("to", ParseInstant)),
            Origins = f.List("origins", o => new RecordingOrigin(o.Text("kind"), o.OptText("name"), o.OptParse("trip", ParseId<TripLink>),
                o.OptParse("item", ParseGuid), o.OptText("file"), o.Bool("gone", false))),
            ReferenceOnly = f.Suggestible("reference_only", (_, _, n) => ParseBool(Scalar(n)), false)!,
            SameAs = f.OptParse("same_as", ParseId<Recording>),
            JoinGroup = JoinGroup(f),
            Accuracy = f.OptParse("accuracy_m", ParseDouble),
            Original = f.OptMap("original") is { } original ? ReadHash(original) : null,
            Segments = f.List("segments", g => new RecordingSegment(g.Values("points", ReadRecordedPoint))),
            Markers = f.List("markers", m => new RecordingMarker(m.OptText("name"), m.Parse("latitude", ParseDouble), m.Parse("longitude", ParseDouble), m.OptParse("time", ParseInstant))),
            Activities = f.List("activities", a => new RecordingActivity(a.Parse("from", ParseInstant), a.Parse("to", ParseInstant), a.Text("kind"))),
            Extensions = f.Rest(),
        };
    }

    /// <summary>The join group; an explicit <c>join_group: null</c> is a declined suggestion, not a missing value.</summary>
    private static Suggested<Guid?> JoinGroup(Fields f)
    {
        var declined = f.Has("join_group") && f.Node("join_group") is null;
        var read = f.Suggestible<Guid?>("join_group", (_, _, n) => n is UnknownScalar { Value: { } v } ? ParseGuid(v) : null, null) ?? new Suggested<Guid?>(null);
        return declined ? read with { Value = null } : read;
    }

    private static UnknownNode Point(RecordedPoint p)
    {
        var values = new List<UnknownNode> { p.Time is { } t ? YamlTree.Typed(Str(t)) : new UnknownScalar(null), YamlTree.Typed(Str(p.Latitude)), YamlTree.Typed(Str(p.Longitude)) };
        if (p.Elevation is { } e) values.Add(YamlTree.Typed(Str(e)));
        return new UnknownSequence(values.ToValueList(), Flow: true);
    }

    private static RecordedPoint ReadRecordedPoint(UnknownNode node, string at)
    {
        if (node is not UnknownSequence { Items.Count: 3 or 4 } s || s.Items.Skip(1).Any(i => i is not UnknownScalar { Value: not null }) || s.Items[0] is not UnknownScalar first)
        {
            throw new ProjectFormatException("schema.shape", $"{at}: a point is [time, latitude, longitude] or [time, latitude, longitude, elevation]; the time may be null.");
        }
        var v = s.Items.Skip(1).Select(i => ((UnknownScalar)i).Value!).ToArray();
        try
        {
            return new RecordedPoint(first.Value is { } t ? ParseInstant(t) : null, ParseDouble(v[0]), ParseDouble(v[1]), v.Length == 3 ? ParseDouble(v[2]) : null);
        }
        catch (Exception e) when (e is System.FormatException or NodaTime.Text.UnparsableValueException)
        {
            throw new ProjectFormatException("schema.value", $"{at}: [{first.Value}, {string.Join(", ", v)}] is not a valid point.");
        }
    }

    // ---- document/trip/<id>.yaml ----

    public static UnknownMapping WriteTripSnapshot(TripSnapshot t) => new Writer()
        .Typed("id", Id(t.Id)).Typed("type", "trip_snapshot").Typed("trip", t.Trip?.ToString("D")).Text("title", t.Title)
        .Typed("start", t.Start is { } s ? Str(s) : null).Typed("end", t.End is { } e ? Str(e) : null).Text("timezone", t.Zone)
        .List("people", t.People, p => new Writer().Typed("id", p.Id.ToString("D")).Text("name", p.Name).Build() with { Flow = true })
        .List("places", t.Places, p => new Writer().Typed("id", p.Id.ToString("D")).Text("name", p.Name).Text("local_name", p.LocalName)
            .Number("latitude", p.Latitude).Number("longitude", p.Longitude).Text("timezone", p.Zone).Build())
        .List("days", t.Days, d => new Writer().Typed("date", Str(d.Date)).List("items", d.Items, i => WriteTripItem(i, t.Zone).Build(), keepEmpty: true).Build())
        .List("unscheduled", t.Unscheduled, i => WriteTripItem(i, t.Zone).Build())
        .List("legs", t.Legs, l => new Writer().Typed("id", l.Id.ToString("D")).Text("kind", l.Kind).Typed("from", l.From.ToString("D")).Typed("to", l.To.ToString("D"))
            .Typed("start", l.Start is { } a ? Str(a) : null).Typed("end", l.End is { } b ? Str(b) : null).Build())
        .List("stays", t.Stays, x => new Writer().Typed("id", x.Id.ToString("D")).Typed("place", x.Place.ToString("D"))
            .List("nights", x.Nights, n => YamlTree.Typed(Str(n)), flow: true).Build())
        .Rest(t.Extensions)
        .Build();

    private static Writer WriteTripItem(TripItem i, string? zone) => new Writer()
        .Typed("id", i.Id.ToString("D")).Text("title", i.Title).Text("kind", i.Kind).Text("category", i.Category)
        .Text("precision", i.Precision == "exact" ? null : i.Precision)
        .Typed("start", i.Start is { } a ? Str(a) : null).Typed("end", i.End is { } b ? Str(b) : null)
        .Text("timezone", i.Zone == zone ? null : i.Zone)
        .Typed("place", i.Place?.ToString("D"))
        .List("people", i.People, g => YamlTree.Typed(g.ToString("D")), flow: true)
        .List("files", i.Files, f => new Writer().Text("path", f.Path).Text("name", f.Name).Text("media_type", f.MediaType).FlowMap("hash", Hash(f.Hash))
            .Typed("length", f.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Build())
        .Typed("parent", i.Parent?.ToString("D"));

    public static TripSnapshot ReadTripSnapshot(UnknownMapping root, string path)
    {
        var f = new Fields(root, path);
        f.Node("type");
        var zone = f.OptText("timezone");
        return new TripSnapshot
        {
            Id = f.Parse("id", ParseId<TripLink>),
            Trip = f.OptParse("trip", ParseGuid),
            Title = f.Text("title"),
            Start = f.OptParse("start", ParseDate),
            End = f.OptParse("end", ParseDate),
            Zone = zone,
            People = f.List("people", p => new TripPerson(p.Parse("id", ParseGuid), p.Text("name"))),
            Places = f.List("places", p => new TripPlace(p.Parse("id", ParseGuid), p.Text("name"), p.OptText("local_name"),
                p.OptParse("latitude", ParseDouble), p.OptParse("longitude", ParseDouble), p.OptText("timezone"))),
            Days = f.List("days", d =>
            {
                var date = d.Parse("date", ParseDate);
                return new TripDay(date, d.List("items", i => ReadTripItem(i, zone) with { Date = date }));
            }),
            Unscheduled = f.List("unscheduled", i => ReadTripItem(i, zone)),
            Legs = f.List("legs", l => new TripLeg(l.Parse("id", ParseGuid), l.Text("kind"), l.Parse("from", ParseGuid), l.Parse("to", ParseGuid),
                l.OptParse("start", ParseInstant), l.OptParse("end", ParseInstant))),
            Stays = f.List("stays", x => new TripStay(x.Parse("id", ParseGuid), x.Parse("place", ParseGuid), x.Parsed("nights", ParseDate))),
            Extensions = f.Rest(),
        };
    }

    private static TripItem ReadTripItem(Fields i, string? zone)
    {
        var start = i.OptParse("start", ParseInstant);
        return new TripItem(
            i.Parse("id", ParseGuid), i.Text("title"), i.Text("kind"), i.OptText("category"), i.OptText("precision") ?? "exact",
            start, i.OptParse("end", ParseInstant), i.OptText("timezone") ?? (start is null ? null : zone), null,
            i.OptParse("place", ParseGuid), i.Parsed("people", ParseGuid),
            i.List("files", x => new TripFile(x.Text("path"), x.Text("name"), x.Text("media_type"), ReadHash(x.Map("hash")), x.OptParse("length", t => long.Parse(t, System.Globalization.CultureInfo.InvariantCulture)) ?? 0)),
            i.OptParse("parent", ParseGuid));
    }

    // ---- document/tracks/<id>.yaml (1.1: a recipe of parts, joins and filters) ----

    public static UnknownMapping WriteTrack(Track t) => new Writer()
        .Typed("id", Id(t.Id)).Typed("type", "track").Text("name", t.Name).Text("kind", t.Kind)
        .Typed("chapter", t.Chapter is { } c ? Id(c) : null)
        .FlowMap("source", t.Source is { } s ? new Writer().Text("kind", s.Kind).Typed("trip", s.Trip is { } trip ? Id(trip) : null)
            .Typed("item", s.Item?.ToString("D")).Typed("group", s.Group?.ToString("D")).Typed("recording", s.Recording is { } r ? Id(r) : null) : null)
        .Bool("edited", t.Edited)
        .List("parts", t.Parts, p => WritePart(p).Build(), keepEmpty: true)
        .Map("filters", t.Filters == TrackFilters.Default ? null : WriteFilters(t.Filters))
        .Rest(t.Extensions)
        .Build();

    private static UnknownNode Position(GeoPosition p) => new UnknownSequence([YamlTree.Typed(Str(p.Latitude)), YamlTree.Typed(Str(p.Longitude))], Flow: true);

    private static Writer? Range(TimeRange? r) => r is null ? null : new Writer().Typed("from", Str(r.From)).Typed("to", Str(r.To));

    private static Writer WritePart(TrackPart part)
    {
        var w = new Writer().Typed("id", part.Id.ToString("D"));
        switch (part)
        {
            case RecordingPart r:
                w.Typed("type", "recording").Typed("recording", Id(r.Recording)).FlowMap("keep", Range(r.Keep))
                    .List("cut", r.Cuts, c => Range(c)!.Build() with { Flow = true })
                    .List("points", r.Edits, e => new Writer().Typed("time", e.Time is { } time ? Str(time) : null).Number("at_m", e.AtMetres)
                        .Add("move_to", e.MoveTo is { } to ? Position(to) : null).Bool("remove", e.Remove).Build() with
                    { Flow = true })
                    .List("segments", r.Segments ?? [], i => YamlTree.Typed(i.ToString(System.Globalization.CultureInfo.InvariantCulture)), flow: true)
                    .Bool("reversed", r.Reversed);
                break;
            case DrawnPart d:
                w.Typed("type", "drawn").List("waypoints", d.Waypoints, p => new Writer().Add("at", Position(p.At)).Typed("time", p.Time is { } time ? Str(time) : null)
                    .Number("elevation", p.Elevation).Typed("media", p.Media is { } m ? Id(m) : null).Build() with
                { Flow = true }, keepEmpty: true);
                break;
            case PhotosPart ph:
                w.Typed("type", "photos").Map("select", new Writer().Typed("chapter", ph.Select.Chapter is { } c ? Id(c) : null)
                    .Typed("from", ph.Select.Range is { } r1 ? Str(r1.From) : null).Typed("to", ph.Select.Range is { } r2 ? Str(r2.To) : null)
                    .Text("camera", ph.Select.Camera).List("media", ph.Select.Media ?? [], m => YamlTree.Typed(Id(m)), flow: true));
                break;
            case LegPart l:
                w.Typed("type", "leg").FlowMap("from", End(l.From)).FlowMap("to", End(l.To)).Typed("shape", Name(l.Shape))
                    .Typed("start", l.Start is { } a ? Str(a) : null).Typed("end", l.End is { } b ? Str(b) : null);
                break;
        }
        return w.Typed("join", part.Join == TrackJoin.Direct ? null : Name(part.Join)).Text("kind", part.Kind).Rest(part.Extensions);
    }

    private static Writer End(LegEnd e) => new Writer().Typed("place", e.Place?.ToString("D")).Typed("media", e.Media is { } m ? Id(m) : null).Add("point", e.Point is { } p ? Position(p) : null);

    private static Writer WriteFilters(TrackFilters f) => new Writer()
        .FlowMap("spikes", new Writer().Bool("on", f.Spikes, skip: null))
        .FlowMap("smooth", new Writer().Typed("strength", Name(f.Smooth)))
        .FlowMap("simplify", new Writer().Bool("on", f.Simplify, skip: null).Number("tolerance_m", f.SimplifyMetres))
        .Map("pauses", new Writer().Bool("on", f.Pauses, skip: null).Typed("min", Str(f.PauseMinimum)).Number("radius_m", f.PauseRadius)
            .List("decisions", f.Decisions, d => new Writer().Typed("at", Str(d.At)).Typed("action", Name(d.Action)).Build() with { Flow = true }))
        .Map("elevation", new Writer().Typed("smooth", Name(f.ElevationSmooth)).Bool("fill_gaps", f.FillElevation, skip: null)
            .List("offsets", f.Offsets, o => new Writer().Typed("part", o.Part.ToString("D")).Number("metres", o.Metres).Build() with { Flow = true }));

    public static Track ReadTrack(UnknownMapping root, string path)
    {
        var f = new Fields(root, path);
        f.Node("type");
        var source = f.OptMap("source");
        var filters = f.OptMap("filters");
        return new Track
        {
            Id = f.Parse("id", ParseId<Track>),
            Name = f.Text("name"),
            Kind = f.OptText("kind") ?? "walk",
            Chapter = f.OptParse("chapter", ParseId<Chapter>),
            Source = source is null ? null : new TrackSource(source.Text("kind"), source.OptParse("trip", ParseId<TripLink>), source.OptParse("item", ParseGuid),
                source.OptParse("group", ParseGuid), source.OptParse("recording", ParseId<Recording>)),
            Edited = f.Bool("edited", false),
            Parts = f.List("parts", ReadPart),
            Filters = filters is null ? TrackFilters.Default : ReadFilters(filters),
            Extensions = f.Rest(),
        };
    }

    private static GeoPosition ReadPosition(UnknownNode? node, string at) =>
        node is UnknownSequence { Items.Count: 2 } s && s.Items.All(i => i is UnknownScalar { Value: not null })
            ? new GeoPosition(ParseDouble(((UnknownScalar)s.Items[0]).Value!), ParseDouble(((UnknownScalar)s.Items[1]).Value!))
            : throw new ProjectFormatException("schema.shape", $"{at}: a position is [latitude, longitude].");

    private static TimeRange? ReadRange(Fields? f) => f is null ? null : new TimeRange(f.Parse("from", ParseInstant), f.Parse("to", ParseInstant));

    private static TrackPart ReadPart(Fields f)
    {
        var id = f.Parse("id", ParseGuid);
        var type = f.Text("type");
        TrackPart part = type switch
        {
            "recording" => new RecordingPart
            {
                Id = id,
                Recording = f.Parse("recording", ParseId<Recording>),
                Keep = ReadRange(f.OptMap("keep")),
                Cuts = f.List("cut", c => ReadRange(c)!),
                Edits = f.List("points", e => new PointEdit(e.OptParse("time", ParseInstant), e.OptParse("at_m", ParseDouble),
                    e.Node("move_to") is { } to ? ReadPosition(to, e.Where + ".move_to") : null, e.Bool("remove", false))),
                Segments = f.Node("segments") is null ? null : f.Parsed("segments", ParseInt),
                Reversed = f.Bool("reversed", false),
            },
            "drawn" => new DrawnPart
            {
                Id = id,
                Waypoints = f.List("waypoints", w => new Waypoint(ReadPosition(w.Node("at"), w.Where + ".at"), w.OptParse("time", ParseInstant),
                    w.OptParse("elevation", ParseDouble), w.OptParse("media", ParseId<MediaItem>))),
            },
            "photos" => ReadPhotos(id, f.Map("select")),
            "leg" => new LegPart
            {
                Id = id,
                From = ReadEnd(f.Map("from")),
                To = ReadEnd(f.Map("to")),
                Shape = f.OptParse("shape", ParseEnum<LegShape>) ?? LegShape.GreatCircle,
                Start = f.OptParse("start", ParseInstant),
                End = f.OptParse("end", ParseInstant),
            },
            _ => throw new ProjectFormatException("schema.value", $"{f.Where}: a part of type {type} is not known."),
        };
        return part with { Join = f.OptParse("join", ParseEnum<TrackJoin>) ?? TrackJoin.Direct, Kind = f.OptText("kind"), Extensions = f.Rest() };
    }

    private static PhotosPart ReadPhotos(Guid id, Fields s)
    {
        var from = s.OptParse("from", ParseInstant);
        var to = s.OptParse("to", ParseInstant);
        var media = s.Node("media") is null ? null : s.Parsed("media", ParseId<MediaItem>);
        return new PhotosPart { Id = id, Select = new MediaSelect(s.OptParse("chapter", ParseId<Chapter>), from is { } a && to is { } b ? new TimeRange(a, b) : null, s.OptText("camera"), media) };
    }

    private static LegEnd ReadEnd(Fields e) =>
        new(e.OptParse("place", ParseGuid), e.OptParse("media", ParseId<MediaItem>), e.Node("point") is { } p ? ReadPosition(p, e.Where + ".point") : null);

    private static TrackFilters ReadFilters(Fields f)
    {
        var d = TrackFilters.Default;
        var spikes = f.OptMap("spikes");
        var smooth = f.OptMap("smooth");
        var simplify = f.OptMap("simplify");
        var pauses = f.OptMap("pauses");
        var elevation = f.OptMap("elevation");
        return new TrackFilters(
            spikes?.Bool("on", d.Spikes) ?? d.Spikes,
            smooth?.OptParse("strength", ParseEnum<SmoothStrength>) ?? d.Smooth,
            simplify?.Bool("on", d.Simplify) ?? d.Simplify,
            simplify?.Number("tolerance_m", d.SimplifyMetres) ?? d.SimplifyMetres,
            pauses?.Bool("on", d.Pauses) ?? d.Pauses,
            pauses?.OptParse("min", ParseDuration) ?? d.PauseMinimum,
            pauses?.Number("radius_m", d.PauseRadius) ?? d.PauseRadius,
            pauses?.List("decisions", x => new PauseDecision(x.Parse("at", ParseInstant), x.Parse("action", ParseEnum<PauseAction>))) ?? [],
            elevation?.OptParse("smooth", ParseEnum<SmoothStrength>) ?? d.ElevationSmooth,
            elevation?.Bool("fill_gaps", d.FillElevation) ?? d.FillElevation,
            elevation?.List("offsets", x => new ElevationOffset(x.Parse("part", ParseGuid), x.Parse("metres", ParseDouble))) ?? []);
    }

    // ---- storyboard.yaml ----

    public static UnknownMapping WriteStoryboard(Storyboard s) => new Writer()
        .Typed("type", "storyboard")
        .List("chapters", s.Chapters, c => WriteChapter(c).Build(), keepEmpty: true)
        .Rest(s.Extensions)
        .Build();

    public static Storyboard ReadStoryboard(UnknownMapping root)
    {
        var f = new Fields(root, "storyboard.yaml");
        f.Node("type");
        var chapters = f.List("chapters", ReadChapter);
        return new Storyboard(chapters) { Extensions = f.Rest() };
    }

    private static Writer WriteChapter(Chapter c) => new Writer()
        .Typed("id", Id(c.Id)).Typed("type", "chapter")
        .Suggestible("title", c.Title, YamlTree.Text, null)
        .Suggestible("span", c.Span, s => Span(s).Build(), ChapterSpan.None)
        .Suggestible("media", c.Media, m => Ids(m), [])
        .List("candidates", c.Candidates, m => YamlTree.Typed(Id(m)), flow: true)
        .Suggestible("region", c.Region, r => Region(r).Build(), MapRegion.Fit)
        .Text("notes", c.Notes.Length == 0 ? null : c.Notes)
        .Typed("trip", c.Trip is { } t ? Id(t) : null)
        .Rest(c.Extensions);

    private static Chapter ReadChapter(Fields f)
    {
        f.Node("type");
        return new Chapter
        {
            Id = f.Parse("id", ParseId<Chapter>),
            Title = f.Suggestible("title", (_, _, n) => Scalar(n), null) ?? throw new ProjectFormatException("schema.required", $"{f.Where}.title is required."),
            Span = f.Suggestible("span", (o, k, n) => ReadSpan(o.Adopt(k, n)), ChapterSpan.None)!,
            Media = f.Suggestible<ValueList<Id<MediaItem>>>("media", (o, k, n) => ReadIds(n, $"{o.Where}.{k}"), [])!,
            Candidates = f.Parsed("candidates", ParseId<MediaItem>),
            Region = f.Suggestible("region", (o, k, n) => ReadRegion(o.Adopt(k, n)), MapRegion.Fit)!,
            Notes = f.OptText("notes") ?? "",
            Trip = f.OptParse("trip", ParseId<TripLink>),
            Extensions = f.Rest(),
        };
    }

    private static Writer Span(ChapterSpan s) => new Writer()
        .List("days", s.Days, d => YamlTree.Typed(Str(d)), flow: true)
        .Typed("from", s.From is { } a ? Str(a) : null).Typed("to", s.To is { } b ? Str(b) : null);

    private static ChapterSpan ReadSpan(Fields f) => new(f.Parsed("days", ParseDate), f.OptParse("from", ParseInstant), f.OptParse("to", ParseInstant));

    private static Writer Region(MapRegion r) => new Writer()
        .Bool("auto", r.Auto, skip: null).Number("padding", r.Padding)
        .FlowMap("bounds", r.Bounds is { } b ? new Writer().Number("south", b.South).Number("west", b.West).Number("north", b.North).Number("east", b.East) : null);

    private static MapRegion ReadRegion(Fields f)
    {
        var bounds = f.OptMap("bounds");
        return new MapRegion(f.Bool("auto", true), f.Number("padding", 0.1),
            bounds is null ? null : new GeoBounds(bounds.Parse("south", ParseDouble), bounds.Parse("west", ParseDouble), bounds.Parse("north", ParseDouble), bounds.Parse("east", ParseDouble)));
    }

    // ---- productions/<id>.yaml ----

    public static UnknownMapping WriteProduction(Production p) => new Writer()
        .Typed("id", Id(p.Id)).Typed("type", "production").Text("kind", p.Kind.Value).Text("title", p.Title).Text("preset", p.Preset)
        .Typed("theme", p.Theme is { } t ? Id(t) : null)
        .Typed("unit", p.Unit == PageUnit.Millimetres ? "mm" : "px")
        .FlowMap("page_size", new Writer().Number("width", p.PageSize.Width).Number("height", p.PageSize.Height))
        .Number("bleed_mm", p.BleedMm)
        .Map("calendar", p.Calendar is { } c ? new Writer().Typed("start", Str(c.Start)).Int("months", c.Months).Typed("layout", Name(c.Layout))
            .Typed("week_start", c.WeekStart.ToString().ToLowerInvariant()).Text("locale", c.Locale).Bool("week_numbers", c.WeekNumbers).Rest(c.Extensions) : null)
        .List("pages", p.Pages, page => WritePage(page).Build(), keepEmpty: true)
        .Rest(p.Extensions)
        .Build();

    public static Production ReadProduction(UnknownMapping root, string path)
    {
        var f = new Fields(root, path);
        f.Node("type");
        var size = f.Map("page_size");
        var calendar = f.OptMap("calendar");
        return new Production
        {
            Id = f.Parse("id", ParseId<Production>),
            Kind = new ProductionKind(f.Text("kind")),
            Title = f.Text("title"),
            Preset = f.OptText("preset"),
            Theme = f.OptParse("theme", ParseId<Theme>),
            Unit = f.Parse("unit", u => u switch { "mm" => PageUnit.Millimetres, "px" => PageUnit.Pixels, _ => throw new System.FormatException(u) }),
            PageSize = new Size(size.Parse("width", ParseDouble), size.Parse("height", ParseDouble)),
            BleedMm = f.OptParse("bleed_mm", ParseDouble),
            Calendar = calendar is null ? null : new CalendarSettings(
                calendar.Parse("start", ParseYearMonth), calendar.Parse("months", ParseInt), calendar.Parse("layout", ParseEnum<CalendarLayout>),
                calendar.Parse("week_start", ParseEnum<NodaTime.IsoDayOfWeek>), calendar.Text("locale"))
            { WeekNumbers = calendar.Bool("week_numbers", false), Extensions = calendar.Rest() },
            Pages = f.List("pages", ReadPage),
            Extensions = f.Rest(),
        };
    }

    private static Writer WritePage(Page p) => new Writer()
        .Typed("id", Id(p.Id)).Typed("type", "page").Typed("chapter", p.Chapter is { } c ? Id(c) : null).Text("template", p.Template)
        .Add("template_params", p.TemplateParams.Count == 0 ? null : new UnknownMapping(p.TemplateParams, Flow: true))
        .Typed("duration", p.Duration is { } d ? Str(d) : null)
        .FlowMap("transition", p.Transition is { } t ? new Writer().Text("kind", t.Kind).Typed("duration", Str(t.Duration)) : null)
        .Bool("edited", p.Edited)
        .Typed("month", p.Month is { } m ? Str(m) : null)
        .Typed("week", p.Week is { } wk ? Str(wk) : null)
        .List("elements", p.Elements, e => WriteElement(e).Build())
        .Rest(p.Extensions);

    private static Page ReadPage(Fields f)
    {
        f.Node("type");
        var transition = f.OptMap("transition");
        return new Page
        {
            Id = f.Parse("id", ParseId<Page>),
            Chapter = f.OptParse("chapter", ParseId<Chapter>),
            Template = f.OptText("template"),
            TemplateParams = f.Node("template_params") switch
            {
                null => [],
                UnknownMapping m => m.Fields,
                _ => throw new ProjectFormatException("schema.shape", $"{f.Where}.template_params: a mapping is needed."),
            },
            Duration = f.OptParse("duration", ParseDuration),
            Transition = transition is null ? null : new Transition(transition.Text("kind"), transition.Parse("duration", ParseDuration)),
            Edited = f.Bool("edited", false),
            Month = f.OptParse("month", ParseYearMonth),
            Week = f.OptParse("week", ParseDate),
            Elements = f.List("elements", ReadElement),
            Extensions = f.Rest(),
        };
    }

    private static Writer WriteElement(Element e)
    {
        var w = new Writer().Typed("id", Id(e.Id)).Typed("type", e switch
        {
            PhotoElement => "photo",
            VideoElement => "video",
            TextElement => "text",
            MapElement => "map",
            ShapeElement => "shape",
            CalendarGridElement => "calendar_grid",
            ElevationProfileElement => "elevation_profile",
            UnknownElement u => u.Kind,
            _ => throw new ArgumentException($"No YAML form for {e.GetType().Name}.", nameof(e)),
        }).Text("slot", e.Slot).FlowMap("frame", RectOf(e.Frame)).Typed("group", e.Group is { } g ? g.ToString("D") : null);
        switch (e)
        {
            case MediaElement m:
                w.Typed("media", m.Media is { } id ? Id(id) : null);
                if (m is VideoElement v)
                {
                    w.FlowMap("clip", new Writer().Typed("from", Str(v.Clip.From)).Typed("to", Str(v.Clip.To)))
                        .Number("volume", v.Volume, skip: 0).Number("speed", v.Speed, skip: 1);
                }
                w.FlowMap("transform", m.Transform == PhotoTransform.None ? null : new Writer()
                        .Number("rotate", m.Transform.Rotate, skip: 0).Bool("mirror_x", m.Transform.MirrorX).Number("scale", m.Transform.Scale, skip: 1)
                        .Add("perspective", m.Transform.Perspective is { } matrix ? Matrix(matrix) : null))
                    .FlowMap("crop", m.Crop == new Rect(0, 0, 1, 1) ? null : RectOf(m.Crop))
                    .Text("mask", m.Mask).Number("corner_radius", m.CornerRadius, skip: 0)
                    .Typed("still", m.Still is { } s ? Str(s) : null)
                    .Map("view", m.View is { } view ? View(view) : null)
                    .Text("caption", m.Caption).Text("alt", m.Alt);
                break;
            case TextElement t:
                w.Text("text", t.Text).Text("resolved_text", t.ResolvedText)
                    .FlowMap("style", new Writer().Text("font", t.Style.Font).Int("weight", t.Style.Weight).Number("size_pt", t.Style.SizePt).Text("color", t.Style.Color))
                    .FlowMap("align", t.Align == TextAlign.StartTop ? null : new Writer().Typed("horizontal", Name(t.Align.Horizontal)).Typed("vertical", Name(t.Align.Vertical)));
                break;
            case MapElement map:
                w.Text("style", map.Style).FlowMap("region", map.Region == MapRegion.Fit ? null : Region(map.Region))
                    .List("layers", map.Layers, YamlTree.Text, flow: true)
                    .List("tracks", map.Tracks, t => YamlTree.Typed(Id(t)), flow: true)
                    .Map("view", map.View is { } mapView ? new Writer().Typed("mode", mapView.Mode == MapViewMode.Tilted ? "tilted" : "top")
                        .Number("bearing", mapView.Bearing).Number("pitch", mapView.Pitch).Typed("fit", mapView.FitTrack ? "track" : "region")
                        .Number("lift", mapView.Lift).Bool("curtain", mapView.Curtain, null).Rest(mapView.Extensions) : null);
                break;
            case ElevationProfileElement profile:
                w.List("tracks", profile.Tracks, t => YamlTree.Typed(Id(t)), flow: true)
                    .Typed("x", profile.X == "distance" ? null : profile.X).Typed("pauses", profile.Pauses == "trim" ? null : profile.Pauses)
                    .FlowMap("y", profile.YFrom is null && profile.YTo is null && profile.Exaggeration == 1 ? null
                        : new Writer().Typed("from", profile.YFrom is { } from ? Scalars.Str(from) : "auto").Typed("to", profile.YTo is { } to ? Scalars.Str(to) : "auto").Number("exaggeration", profile.Exaggeration, skip: 1))
                    .Typed("units", profile.Units == "metric" ? null : profile.Units).Text("fill", profile.Fill)
                    .FlowMap("line", profile.Stroke is null && profile.WidthPt == 1.4 ? null : new Writer().Text("stroke", profile.Stroke).Number("width_pt", profile.WidthPt, skip: 1.4))
                    .List("markers", profile.Markers, YamlTree.Text, flow: true).List("labels", profile.Labels, YamlTree.Text, flow: true);
                break;
            case ShapeElement shape:
                w.Text("shape", shape.Shape).Text("fill", shape.Fill).Text("stroke", shape.Stroke);
                break;
            case CalendarGridElement grid:
                w.Text("month", grid.Month).List("marks", grid.Marks, m => new Writer().Typed("date", Str(m.Date)).Text("text", m.Text).Build() with { Flow = true });
                break;
        }
        return w.Rest(e.Extensions);
    }

    private static MapPerspective ReadMapView(Fields v) => new(
        v.OptText("mode") == "tilted" ? MapViewMode.Tilted : MapViewMode.Top,
        v.Number("bearing", 0), Math.Clamp(v.Number("pitch", 55), 0, MapPerspective.MaxPitch), v.OptText("fit") != "region", v.Number("lift", 3), v.Bool("curtain", true))
    {
        Extensions = v.Rest(),
    };

    private static ElevationProfileElement ReadProfile(Fields f, Id<Element> id, Rect frame)
    {
        var line = f.OptMap("line");
        var y = f.OptMap("y");
        double? End(string key) => y?.OptText(key) is { } text && text != "auto" ? Scalars.ParseDouble(text) : null;
        return new ElevationProfileElement
        {
            Id = id,
            Frame = frame,
            Tracks = f.Parsed("tracks", ParseId<Track>),
            X = f.OptText("x") ?? "distance",
            Pauses = f.OptText("pauses") ?? "trim",
            YFrom = End("from"),
            YTo = End("to"),
            Exaggeration = y?.Number("exaggeration", 1) ?? 1,
            Units = f.OptText("units") ?? "metric",
            Fill = f.OptText("fill"),
            Stroke = line?.OptText("stroke"),
            WidthPt = line?.Number("width_pt", 1.4) ?? 1.4,
            Markers = f.Texts("markers"),
            Labels = f.Texts("labels"),
        };
    }

    private static Element ReadElement(Fields f)
    {
        var type = f.Text("type");
        var id = f.Parse("id", ParseId<Element>);
        var slot = f.OptText("slot");
        var frame = ReadRect(f.Map("frame"));
        var group = f.OptParse("group", ParseGuid);
        Element element = type switch
        {
            "photo" => ReadMediaElement(f, new PhotoElement { Id = id, Frame = frame }),
            "video" => ReadMediaElement(f, ReadVideo(f, id, frame)),
            "text" => ReadText(f, id, frame),
            "map" => new MapElement
            {
                Id = id,
                Frame = frame,
                Style = f.Text("style"),
                Region = f.OptMap("region") is { } region ? ReadRegion(region) : MapRegion.Fit,
                Layers = f.Texts("layers"),
                Tracks = f.Parsed("tracks", ParseId<Track>),
                View = f.OptMap("view") is { } mapView ? ReadMapView(mapView) : null,
            },
            "elevation_profile" => ReadProfile(f, id, frame),
            "shape" => new ShapeElement { Id = id, Frame = frame, Shape = f.Text("shape"), Fill = f.OptText("fill"), Stroke = f.OptText("stroke") },
            "calendar_grid" => new CalendarGridElement
            {
                Id = id,
                Frame = frame,
                Month = f.Text("month"),
                Marks = f.List("marks", m => new CalendarMark(m.Parse("date", ParseDate), m.Text("text"))),
            },
            _ => new UnknownElement { Id = id, Frame = frame, Kind = type },
        };
        return element with { Slot = slot, Group = group, Extensions = f.Rest() };
    }

    private static VideoElement ReadVideo(Fields f, Id<Element> id, Rect frame)
    {
        var clip = f.Map("clip");
        return new VideoElement
        {
            Id = id,
            Frame = frame,
            Clip = new ClipRange(clip.Parse("from", ParseDuration), clip.Parse("to", ParseDuration)),
            Volume = f.Number("volume", 0),
            Speed = f.Number("speed", 1),
        };
    }

    private static TextElement ReadText(Fields f, Id<Element> id, Rect frame)
    {
        var style = f.Map("style");
        var align = f.OptMap("align");
        return new TextElement
        {
            Id = id,
            Frame = frame,
            Text = f.Text("text"),
            ResolvedText = f.OptText("resolved_text"),
            Style = new TextStyle(style.Text("font"), style.Parse("weight", ParseInt), style.Parse("size_pt", ParseDouble), style.Text("color")),
            Align = align is null ? TextAlign.StartTop : new TextAlign(align.Parse("horizontal", ParseEnum<Alignment>), align.Parse("vertical", ParseEnum<Alignment>)),
        };
    }

    private static MediaElement ReadMediaElement(Fields f, MediaElement element)
    {
        var transform = f.OptMap("transform");
        var crop = f.OptMap("crop");
        var view = f.OptMap("view");
        return element with
        {
            Media = f.OptParse("media", ParseId<MediaItem>),
            Transform = transform is null ? PhotoTransform.None : new PhotoTransform(
                transform.Number("rotate", 0), transform.Bool("mirror_x", false), transform.Number("scale", 1),
                transform.Node("perspective") is { } m ? ReadMatrix(m, $"{transform.Where}.perspective") : null),
            Crop = crop is null ? new Rect(0, 0, 1, 1) : ReadRect(crop),
            Mask = f.OptText("mask"),
            CornerRadius = f.Number("corner_radius", 0),
            Still = f.OptParse("still", ParseDuration),
            View = view is null ? null : ReadView(view),
            Caption = f.OptText("caption"),
            Alt = f.OptText("alt"),
        };
    }

    private static Writer View(SphericalView v) => new Writer()
        .Typed("mode", Name(v.Mode)).Number("yaw", v.Angles.Yaw).Number("pitch", v.Angles.Pitch).Number("roll", v.Angles.Roll).Number("fov", v.FieldOfView)
        .List("keyframes", v.Keyframes, k => new Writer().Number("at", k.At).Number("yaw", k.Angles.Yaw).Number("pitch", k.Angles.Pitch)
            .Number("roll", k.Angles.Roll).Number("fov", k.FieldOfView).Text("easing", k.Easing).Build() with
        { Flow = true });

    private static SphericalView ReadView(Fields f) => new(
        f.Parse("mode", ParseEnum<ViewMode>),
        new ViewAngles(f.Number("yaw", 0), f.Number("pitch", 0), f.Number("roll", 0)),
        f.Parse("fov", ParseDouble),
        f.List("keyframes", k => new ViewKeyframe(k.Parse("at", ParseDouble), new ViewAngles(k.Number("yaw", 0), k.Number("pitch", 0), k.Number("roll", 0)), k.Parse("fov", ParseDouble), k.OptText("easing"))));

    // ---- shared shapes ----

    private static Writer Hash(ContentHash h) => new Writer().Typed("algorithm", h.Algorithm).Add("value", YamlTree.Token(h.Value));

    private static ContentHash ReadHash(Fields f) => new(f.Text("algorithm"), f.Text("value"));

    private static Writer Angles(ViewAngles v) => new Writer().Number("yaw", v.Yaw).Number("pitch", v.Pitch).Number("roll", v.Roll);

    private static ViewAngles ReadAngles(Fields f) => new(f.Number("yaw", 0), f.Number("pitch", 0), f.Number("roll", 0));

    private static Writer RectOf(Rect r) => new Writer().Number("x", r.X).Number("y", r.Y).Number("width", r.Width).Number("height", r.Height);

    private static Rect ReadRect(Fields f) => new(f.Number("x", 0), f.Number("y", 0), f.Parse("width", ParseDouble), f.Parse("height", ParseDouble));

    private static UnknownSequence Matrix(Transform3 t) => new(
        new[] { t.M11, t.M12, t.M13, t.M21, t.M22, t.M23, t.M31, t.M32, t.M33 }.Select(v => (UnknownNode)YamlTree.Typed(Str(v))).ToValueList(), Flow: true);

    private static Transform3 ReadMatrix(UnknownNode node, string at)
    {
        if (node is not UnknownSequence { Items.Count: 9 } s) throw new ProjectFormatException("schema.shape", $"{at}: nine numbers are needed.");
        var v = s.Items.Select(i => i is UnknownScalar { Value: { } t } ? ParseDouble(t) : throw new ProjectFormatException("schema.shape", $"{at}: nine numbers are needed.")).ToArray();
        return new Transform3(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8]);
    }

    private static UnknownSequence Ids(ValueList<Id<MediaItem>> ids) => new(ids.Select(i => (UnknownNode)YamlTree.Typed(Id(i))).ToValueList(), Flow: true);

    private static ValueList<Id<MediaItem>> ReadIds(UnknownNode node, string at) => node is UnknownSequence s
        ? s.Items.Select(i => i is UnknownScalar { Value: { } v } ? ParseId<MediaItem>(v) : throw new ProjectFormatException("schema.shape", $"{at}: ids are needed.")).ToValueList()
        : throw new ProjectFormatException("schema.shape", $"{at}: a list is needed.");

    private static string Scalar(UnknownNode node) => node is UnknownScalar { Value: { } v } ? v : throw new ProjectFormatException("schema.shape", "A text is needed.");

    // ---- suggestions: value, <key>_suggestion and <key>_by ----

    private static Writer Suggestible<T>(this Writer w, string key, Suggested<T> s, Func<T, UnknownNode> write, T? skip)
    {
        var isDefault = s.Suggestion is null && s.OverriddenBy is null && skip is not null && EqualityComparer<T>.Default.Equals(s.Value, skip);
        if (isDefault) return w;
        w.Add(key, write(s.Value));
        if (s.Suggestion is { } g)
        {
            w.Map($"{key}_suggestion", new Writer().Add("value", write(g.Value)).Typed("basis", Name(g.Basis))
                .Number("confidence", g.Confidence).Text("reason", g.ReasonKey));
        }
        return w.Typed($"{key}_by", s.OverriddenBy is { } by ? Name(by) : null);
    }

    private static Suggested<T>? Suggestible<T>(this Fields f, string key, Func<Fields, string, UnknownNode, T> read, T? fallback)
    {
        var node = f.Node(key);
        var suggestion = f.OptMap($"{key}_suggestion");
        var by = f.OptParse($"{key}_by", ParseEnum<CommandOrigin>);
        if (node is null && suggestion is null && by is null) return fallback is null ? null : new Suggested<T>(fallback);
        var proposed = suggestion is null ? null : new Suggestion<T>(
            read(suggestion, "value", suggestion.Node("value") ?? throw new ProjectFormatException("schema.required", $"{f.Where}.{key}_suggestion.value is required.")),
            suggestion.Parse("basis", ParseEnum<SuggestionBasis>), suggestion.Number("confidence", 0), suggestion.Text("reason"));
        var value = node is not null ? read(f, key, node) : proposed is not null ? proposed.Value : fallback!;
        return new Suggested<T>(value, proposed, by);
    }
}
