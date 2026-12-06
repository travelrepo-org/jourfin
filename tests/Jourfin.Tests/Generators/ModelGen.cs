using CsCheck;
using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;
using Size = Jourfin.Core.Size;

namespace Jourfin.Tests.Generators;

/// <summary>
/// Generators of whole projects and their parts, for property tests now and in later milestones. Every generated
/// project is valid: ids are unique and every reference points at something in the project. Unknown data appears
/// at every level in a form a YAML writer can repeat exactly.
/// </summary>
public static class ModelGen
{
    private static readonly string[] Words =
    [
        "Tokyo", "Kyoto", "Nara", "Osaka", "Nikko", "Hamburg", "Wellington", "Picton", "Montreal", "Lyon",
        "Fushimi Inari Taisha", "Arashiyama Bamboo Grove", "Kegon Falls", "Spring in Japan", "Kyoto: day 3",
        "yes", "1234567", "#harbour", "{{chapter.title}}", "Sam's notes", "  spaced", "ferry\nto Picton", "Über den Fluss", "null",
    ];

    private static readonly UnknownNode NullScalar = new UnknownScalar(null);

    private static readonly Id<MediaItem>? NoMedia = null;

    private static Gen<string> Pick(params string[] values) => Gen.Int[0, values.Length - 1].Select(i => values[i]);

    private static Gen<T?> OrNull<T>(Gen<T> gen) where T : class
    {
        T? none = null;
        return Gen.Frequency((1, Gen.Const(none)), (2, gen.Select(v => (T?)v)));
    }

    public static readonly Gen<string> Text = Gen.OneOf(Pick(Words), Gen.String[Gen.Char["abcdefghijKLMNOPÄÖÜäöüßéè 0123456789-:#'\"{}[],.?!"], 1, 24]);

    public static readonly Gen<string> Token = Gen.String[Gen.Char["abcdefghijklmnopqrstuvwxyz-"], 1, 12].Select(s => "j" + s);

    public static readonly Gen<Instant> Instant = Gen.Long[1_600_000_000_000L, 1_900_000_000_000L].Select(NodaTime.Instant.FromUnixTimeMilliseconds);

    public static readonly Gen<LocalDate> Date = Gen.Int[0, 3650].Select(d => new LocalDate(2026, 1, 1).PlusDays(d));

    public static readonly Gen<Duration> Duration = Gen.Long[0, 3_600_000].Select(NodaTime.Duration.FromMilliseconds);

    public static readonly Gen<double> Number = Gen.OneOf(Gen.Int[-500, 5000].Select(i => (double)i), Gen.Double[-1000, 1000]);

    public static readonly Gen<ContentHash> Hash = Gen.Byte.Array[32].Select(b => ContentHash.Sha256(Convert.ToHexStringLower(b)));

    // ---- unknown data, in shapes YAML gives back as they were ----

    private static readonly Gen<UnknownNode> Scalar = Gen.OneOf<UnknownNode>(
        Pick("calm", "harbour", "42", "true", "2027-10-02").Select(v => (UnknownNode)new UnknownScalar(v)),
        Text.Select(v => (UnknownNode)new UnknownScalar(v, ScalarStyle.DoubleQuoted)),
        Gen.Const(NullScalar));

    private static Gen<UnknownNode> Node(int depth) => depth == 0
        ? Scalar
        : Gen.Frequency(
            (3, Scalar),
            (1, Scalar.Array[1, 3].Select(items => (UnknownNode)new UnknownSequence(items.ToValueList(), Flow: true))),
            (1, Field(depth - 1).Array[1, 3].Select(fields => (UnknownNode)new UnknownMapping(Distinct(fields)))));

    private static Gen<UnknownField> Field(int depth) => Gen.Select(Token, Node(depth), (k, v) => new UnknownField(k, v));

    private static ValueList<UnknownField> Distinct(IEnumerable<UnknownField> fields) => fields.DistinctBy(f => f.Key).ToValueList();

    // A namespace in `extensions` is always a mapping (PROJECT_FORMAT.md §7).
    private static readonly Gen<UnknownField> Namespace = Gen.Select(Token, Field(1).Array[1, 3], (k, fields) => new UnknownField(k, new UnknownMapping(Distinct(fields))));

    /// <summary>Unknown fields and namespaces, often none. Unknown keys start with "x-" so they never meet a known key.</summary>
    public static readonly Gen<Extensions> Extensions = Gen.Frequency(
        (3, Gen.Const(global::Jourfin.Core.Extensions.Empty)),
        (1, Gen.Select(Namespace.Array[0, 2], Field(1).Array[0, 2], (ns, unknown) =>
        {
            var e = new Extensions(Distinct(ns), Distinct(unknown.Select(f => f with { Key = "x-" + f.Key })));
            return e.IsEmpty ? global::Jourfin.Core.Extensions.Empty : e;
        })));

    // ---- parts ----

    public static Gen<Suggested<T>> Suggestible<T>(Gen<T> value) => Gen.OneOf(
        value.Select(v => new Suggested<T>(v)),
        value.Select(v => Suggested<T>.Manual(v, CommandOrigin.Assistant)),
        Gen.Select(value, value, Gen.Double[0, 1], (v, s, c) => new Suggested<T>(s, new Suggestion<T>(s, SuggestionBasis.Clustering, Math.Round(c, 3), "Suggestion.Test"))),
        Gen.Select(value, value, Gen.Double[0, 1], (v, s, c) => new Suggested<T>(v, new Suggestion<T>(s, SuggestionBasis.Trip, Math.Round(c, 3), "Suggestion.Test"), CommandOrigin.User)));

    public static readonly Gen<SphericalView> View = Gen.Select(Gen.Enum<ViewMode>(), Gen.Int[-180, 180], Gen.Int[-90, 90], Gen.Int[20, 120],
        Gen.Select(Gen.Double[0, 1], Gen.Int[-180, 180], Gen.Int[20, 120], (at, yaw, fov) => new ViewKeyframe(Math.Round(at, 2), new ViewAngles(yaw, 0, 0), fov, "ease-in-out")).Array[0, 3],
        (mode, yaw, pitch, fov, keys) => new SphericalView(mode, new ViewAngles(yaw, pitch, 0), fov, keys.ToValueList()));

    /// <summary>A media item from one of the sources.</summary>
    public static Gen<MediaItem> Media(IReadOnlyList<Id<MediaSource>> sources) =>
        Gen.Select(Gen.Guid, Gen.Enum<MediaKind>(), Hash, Text, Gen.Int[0, sources.Count - 1], Gen.Int[0, 8000],
            Gen.Select(Instant.Nullable(), Gen.Double[-89, 89].Nullable(), Gen.Bool, Extensions, (taken, lat, flat, ext) => (taken, lat, flat, ext)),
            Gen.Select(Hash, Duration, Text.Array[0, 3], (motion, length, tags) => (motion, length, tags)),
            (id, kind, hash, name, source, size, a, b) => new MediaItem
            {
                Id = new Id<MediaItem>(id),
                Kind = kind,
                Hash = hash,
                Stored = a.flat ? StoredForm.Original : StoredForm.None,
                Name = name,
                MediaType = kind == MediaKind.Video ? "video/mp4" : "image/jpeg",
                Source = sources[source],
                Width = size,
                Height = size / 2,
                Duration = kind == MediaKind.Video ? b.length : null,
                Projection = a.flat ? new Suggested<Projection>(Projection.Flat) : Suggested<Projection>.Of(new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 1, "Suggestion.Test")),
                InitialView = a.flat ? null : new ViewAngles(0, 0, 0),
                Motion = kind == MediaKind.Photo && size % 3 == 0 ? new MotionClip(b.motion, "video/mp4", b.length, NodaTime.Duration.Zero) : null,
                // Times in turn: UTC, a wall time with the offset the file recorded, a wall time a clock corrected.
                Taken = a.taken is { } t
                    ? (size % 3) switch
                    {
                        0 => new CaptureTime(null, null, t, TimeConfidence.Exact, TimeBasis.Utc),
                        1 => new CaptureTime(t.InUtc().LocalDateTime.PlusHours(9), null, t, TimeConfidence.Exact, TimeBasis.Zoned, Offset.FromHours(9)),
                        _ => new CaptureTime(t.InUtc().LocalDateTime.PlusHours(2), null, t, TimeConfidence.Exact, TimeBasis.LocalCalibrated),
                    }
                    : null,
                // Positions in turn: derived with the device's own fix kept aside, or set by hand.
                Position = a.lat is { } lat ? new TimelinePosition(Math.Round(lat, 5), Math.Round(lat * 2 % 180, 5), null, size % 2 == 0 ? Provenance.Interpolated : Provenance.Manual, 25, size % 2 == 0 ? id : null) : null,
                Gps = a.lat is { } fix && size % 4 < 2 ? new TimelinePosition(Math.Round(fix / 2, 5), Math.Round(fix % 90, 5), size % 5 == 0 ? 12.5 : null, Provenance.Measured, 10) : null,
                Tags = b.tags.ToValueList(),
                Caption = size % 2 == 0 ? name : null,
                Extensions = a.ext,
            });

    /// <summary>An element; photos and videos show items from the library, or nothing.</summary>
    public static Gen<Element> Element(IReadOnlyList<Id<MediaItem>> media)
    {
        var frame = Gen.Select(Gen.Int[0, 200], Gen.Int[0, 200], Gen.Int[1, 300], Gen.Int[1, 300], (x, y, w, h) => new Rect(x, y, w, h));
        Gen<Id<MediaItem>?> shown = media.Count == 0 ? Gen.Const(NoMedia) : Gen.Int[0, media.Count].Select(i => i == media.Count ? (Id<MediaItem>?)null : media[i]);
        var id = Gen.Guid.Select(g => new Id<Element>(g));
        return Gen.Frequency(
            (3, Gen.Select(id, frame, shown, OrNull(View), Extensions, (i, f, m, v, e) => (Element)new PhotoElement { Id = i, Frame = f, Media = m, View = v, Still = v is null ? null : NodaTime.Duration.FromSeconds(2), Extensions = e })),
            (1, Gen.Select(id, frame, shown, Duration, (i, f, m, d) => (Element)new VideoElement { Id = i, Frame = f, Media = m, Clip = new ClipRange(d, d + NodaTime.Duration.FromSeconds(4)), Volume = 0.5, Speed = 1 })),
            (2, Gen.Select(id, frame, Text, Gen.Int[1, 9], (i, f, t, w) => (Element)new TextElement { Id = i, Frame = f, Text = t, Style = new TextStyle("Plus Jakarta Sans", w * 100, 12, "@text"), Align = new TextAlign(Alignment.Center, Alignment.End) })),
            (1, Gen.Select(id, frame, (i, f) => (Element)new MapElement { Id = i, Frame = f, Style = "jourfin.maps.outline", Layers = ["land", "track"] })),
            (1, Gen.Select(id, frame, (i, f) => (Element)new ShapeElement { Id = i, Frame = f, Shape = "rect", Fill = "@accent-soft" })),
            (1, Gen.Select(id, frame, Gen.Bool, Gen.Int[1, 30], (i, f, time, w) => (Element)new ElevationProfileElement
            {
                Id = i,
                Frame = f,
                X = time ? "time" : "distance",
                Pauses = time ? "keep" : "trim",
                Units = time ? "imperial" : "metric",
                Fill = time ? "@accent-soft" : null,
                Stroke = time ? "#0F766E" : null,
                WidthPt = w / 10.0,
                YFrom = time ? null : -w * 10,
                YTo = time ? w * 100 : null,
                Exaggeration = time ? 1 : w / 4.0,
                Markers = time ? ["pauses"] : ["highest", "photos"],
                Labels = time ? [] : ["start", "end", "highest"],
            })),
            (1, Gen.Select(id, frame, Date, Text, (i, f, d, t) => (Element)new CalendarGridElement { Id = i, Frame = f, Month = "{{page.month}}", Marks = [new CalendarMark(d, t)] })));
    }

    /// <summary>A page of a production of a kind.</summary>
    public static Gen<Page> Page(ProductionKind kind, IReadOnlyList<Id<MediaItem>> media, IReadOnlyList<Id<Chapter>> chapters) =>
        Gen.Select(Gen.Guid, Element(media).Array[0, 4], Gen.Int[0, chapters.Count], Gen.Bool, Extensions, (id, elements, chapter, edited, ext) => new Page
        {
            Id = new Id<Page>(id),
            Chapter = chapter < chapters.Count ? chapters[chapter] : null,
            Template = edited ? "jourfin.pages.two-photos-map" : null,
            Duration = kind.IsTimed ? NodaTime.Duration.FromSeconds(6) : null,
            Transition = kind.IsTimed ? new Transition("dissolve", NodaTime.Duration.FromMilliseconds(800)) : null,
            Edited = edited,
            Elements = elements.DistinctBy(e => e.Id).ToValueList(),
            Extensions = ext,
        });

    /// <summary>A production of any kind with pages.</summary>
    public static Gen<Production> Production(IReadOnlyList<Id<MediaItem>> media, IReadOnlyList<Id<Chapter>> chapters) =>
        Gen.Int[0, 3].SelectMany(k =>
        {
            var kind = new[] { ProductionKind.PhotoBook, ProductionKind.Slideshow, ProductionKind.Video, ProductionKind.Calendar }[k];
            return Gen.Select(Gen.Guid, Text, Page(kind, media, chapters).Array[0, 3], Extensions, (id, title, pages, ext) => new Production
            {
                Id = new Id<Production>(id),
                Kind = kind,
                Title = title,
                Unit = kind.IsTimed ? PageUnit.Pixels : PageUnit.Millimetres,
                PageSize = kind.IsTimed ? new Size(1920, 1080) : new Size(297, 210),
                BleedMm = kind == ProductionKind.PhotoBook ? 3 : null,
                Calendar = kind == ProductionKind.Calendar ? new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Month, IsoDayOfWeek.Monday, "de") : null,
                Pages = pages.DistinctBy(p => p.Id).ToValueList(),
                Extensions = ext,
            });
        });

    /// <summary>A chapter choosing and suggesting items from the library.</summary>
    public static Gen<Chapter> Chapter(IReadOnlyList<Id<MediaItem>> media) =>
        Gen.Select(Gen.Guid, Suggestible(Text), Gen.Int[0, media.Count], Date.Array[0, 3], Extensions, (id, title, take, days, ext) => new Chapter
        {
            Id = new Id<Chapter>(id),
            Title = title,
            Span = days.Length == 0 ? new Suggested<ChapterSpan>(ChapterSpan.None) : Suggested<ChapterSpan>.Manual(new ChapterSpan(days.Distinct().ToValueList())),
            Media = new Suggested<ValueList<Id<MediaItem>>>(media.Take(take).ToValueList()),
            Candidates = media.Skip(take).Take(2).ToValueList(),
            Notes = take % 2 == 0 ? "" : "Rain all day",
            Extensions = ext,
        });

    /// <summary>A whole, valid project.</summary>
    public static readonly Gen<Project> Project =
        Gen.Select(Gen.Guid, Text, Gen.Bool, Instant, Extensions).SelectMany(head =>
        {
            var (projectId, title, portable, created, ext) = head;
            var sources = new[] { new Id<MediaSource>(Guid.CreateVersion7()), new Id<MediaSource>(Guid.CreateVersion7()) };
            return Media(sources).Array[0, 5].SelectMany(library =>
            {
                var items = library.DistinctBy(m => m.Id).ToList();
                var ids = items.Select(m => m.Id).ToList();
                return Chapter(ids).Array[0, 3].SelectMany(chapters =>
                {
                    var chapterIds = chapters.Select(c => c.Id).Distinct().ToList();
                    return Gen.Select(Production(ids, chapterIds).Array[0, 3], Gen.Select(Gen.Guid, Text, Instant).Array[0, 2], (productions, tracks) => new Project
                    {
                        Id = new Id<Project>(projectId),
                        Title = title,
                        Language = portable ? "en" : "de",
                        Mode = portable ? StorageMode.Portable : StorageMode.Linked,
                        Manifest = new Manifest { Format = Manifest.CurrentFormat, CreatedWith = "Jourfin 0.1.0", Created = created, Modified = created },
                        Sources = [MediaSource.Added(sources[0]), new MediaSource { Id = sources[1], Kind = SourceKind.Folder, Name = "Camera", Root = "/home/alex/Pictures/Japan 2027", Include = ["*.jpg"] }],
                        Library = items.ToValueList(),
                        LibraryExtensions = ext,
                        // Recordings: one per generated track time, with every optional field in turn.
                        Recordings = tracks.DistinctBy(t => t.Item1).Select((t, i) => new Recording
                        {
                            Id = new Id<Recording>(RecordingId(t.Item1)),
                            Name = t.Item2,
                            Device = i % 2 == 0 ? "Forerunner 265" : null,
                            SourceName = "nara.gpx",
                            SourceFormat = i % 2 == 0 ? "gpx" : "google-history",
                            Range = i % 2 == 0 ? null : new TimeRange(t.Item3, t.Item3.Plus(NodaTime.Duration.FromHours(1))),
                            Origins = [RecordingOrigin.Import("nara.gpx"), .. i % 2 == 0 ? new[] { RecordingOrigin.FromTrip(new Id<TripLink>(Guid.CreateVersion7()), null, "assets/sha256/ab/ab", "nara.gpx") with { Gone = true } } : []],
                            ReferenceOnly = i % 2 == 0 ? new Suggested<bool>(false) : Suggested<bool>.Of(new Suggestion<bool>(true, SuggestionBasis.Content, 0.8, "Suggestion.SameWay")),
                            JoinGroup = i % 2 == 0 ? new Suggested<Guid?>(null) : Suggested<Guid?>.Of(new Suggestion<Guid?>(t.Item1, SuggestionBasis.Content, 0.7, "Suggestion.JoinRecordings")).Override(null, CommandOrigin.User),
                            Accuracy = i % 2 == 0 ? null : 7.5,
                            Original = new ContentHash("sha256", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(t.Item1.ToByteArray()))),
                            Segments = [new RecordingSegment([new RecordedPoint(t.Item3, 34.6851, 135.843, 100.5), new RecordedPoint(null, 34.6853, 135.8429, null)])],
                            Markers = i % 2 == 0 ? [new RecordingMarker("Todai-ji", 34.689, 135.8398, null)] : [],
                            Activities = i % 2 == 0 ? [] : [new RecordingActivity(t.Item3, t.Item3.Plus(NodaTime.Duration.FromMinutes(20)), "walk")],
                            Extensions = ext,
                        }).OrderBy(r => r.Id).ToValueList(),
                        // Tracks: one per recording, with every kind of part, join and filter in turn.
                        Tracks = tracks.DistinctBy(t => t.Item1).Select((t, i) => new Track
                        {
                            Id = new Id<Track>(t.Item1),
                            Name = t.Item2,
                            Kind = i % 2 == 0 ? "hike" : "walk",
                            Chapter = chapterIds.Count > 0 && i % 2 == 0 ? chapterIds[0] : null,
                            Source = i % 2 == 0 ? new TrackSource("join", Group: t.Item1) : null,
                            Edited = i % 2 == 0,
                            Parts =
                            [
                                new RecordingPart
                                {
                                    Id = Guid.CreateVersion7(), Recording = new Id<Recording>(RecordingId(t.Item1)),
                                    Keep = i % 2 == 0 ? new TimeRange(t.Item3, t.Item3.Plus(NodaTime.Duration.FromHours(2))) : null,
                                    Cuts = i % 2 == 0 ? [new TimeRange(t.Item3.Plus(NodaTime.Duration.FromMinutes(30)), t.Item3.Plus(NodaTime.Duration.FromMinutes(45)))] : [],
                                    Edits = i % 2 == 0 ? [new PointEdit(t.Item3, null, new GeoPosition(34.6852, 135.8431)), new PointEdit(null, 120.5, null, Remove: true)] : [],
                                    Segments = i % 2 == 0 ? [0] : null,
                                    Reversed = i % 2 == 1,
                                    Extensions = ext,
                                },
                                new DrawnPart { Id = Guid.CreateVersion7(), Join = TrackJoin.Line, Waypoints = [new Waypoint(new GeoPosition(34.6853, 135.8429), t.Item3, 101.5), new Waypoint(new GeoPosition(34.686, 135.842), null, null, ids.Count > 0 ? ids[0] : null)] },
                                new PhotosPart { Id = Guid.CreateVersion7(), Kind = "walk", Select = new MediaSelect(chapterIds.Count > 0 ? chapterIds[0] : null, new TimeRange(t.Item3, t.Item3.Plus(NodaTime.Duration.FromHours(1))), "SONY ILCE-7M4", ids.Count > 0 ? [ids[0]] : null) },
                                new LegPart { Id = Guid.CreateVersion7(), Join = TrackJoin.Gap, Kind = "flight", From = new LegEnd(Point: new GeoPosition(34.432, 135.2304)), To = new LegEnd(Place: t.Item1), Shape = i % 2 == 0 ? LegShape.Arc : LegShape.GreatCircle, Start = t.Item3, End = t.Item3.Plus(NodaTime.Duration.FromHours(12)) },
                            ],
                            Filters = i % 2 == 0 ? TrackFilters.Default : TrackFilters.Default with { Smooth = SmoothStrength.Strong, Simplify = true, Decisions = [new PauseDecision(t.Item3, PauseAction.Trim)], Offsets = [new ElevationOffset(t.Item1, -4)] },
                            Extensions = ext,
                        }).OrderBy(t => t.Id).ToValueList(),
                        // Clocks: calibrated with its anchor and residual, and manual with photo anchors and a drift.
                        Clocks = items.Count == 0 ? [] :
                        [
                            new ClockOffset { Id = new Id<ClockOffset>(RecordingId(projectId)), Camera = "SONY ILCE-7M4", Offset = NodaTime.Duration.FromHours(7), Zone = "Asia/Tokyo", Basis = ClockBasis.Calibrated,
                                Anchor = new ClockAnchor(items[0].Id, created), Residual = NodaTime.Duration.FromSeconds(8), Reference = created.InUtc().LocalDateTime, Extensions = ext },
                            new ClockOffset { Id = new Id<ClockOffset>(RecordingId(items[0].Id.Value)), Camera = "OM Digital Solutions TG-7", Offset = NodaTime.Duration.FromMinutes(-5), Zone = portable ? "Asia/Tokyo" : null, Basis = ClockBasis.Manual,
                                Drift = portable ? NodaTime.Duration.FromSeconds(-20) : null, Reference = portable ? created.InUtc().LocalDateTime : null,
                                Anchors = [new PhotoAnchor(items[0].Id, created), new PhotoAnchor(items[^1].Id, null, projectId)] },
                        ],
                        DeclinedTracks = portable ? [] : ["join:" + projectId.ToString("D")],
                        // An embedded template, with a file beside its manifest and text that needs quoting.
                        Templates = portable ? [] : [new EmbeddedTemplate("alex.pages.notes", [new TemplateFile("template.yaml", "id: alex.pages.notes\nkind: page\nversion: 2\nname: {en: Notes, de: Notizen}\nlayout:\n  slots:\n    - {id: body, element: text, frame: {x: 0, y: 0, width: 100%, height: 100%}}\n"), new TemplateFile("README.md", "Notes ü: \"quoted\"\n")])],
                        Storyboard = new Storyboard(chapters.DistinctBy(c => c.Id).ToValueList()),
                        Productions = productions.DistinctBy(p => p.Id).ToValueList(),
                        Privacy = portable ? PrivacySettings.Default : new PrivacySettings([], 100),
                        Extensions = ext,
                    });
                });
            });
        }).Where(UniqueIds);

    /// <summary>The id of the recording a generated track uses.</summary>
    private static Guid RecordingId(Guid track)
    {
        var bytes = track.ToByteArray();
        bytes[0] ^= 0x5A;
        return new Guid(bytes);
    }

    private static bool UniqueIds(Project p)
    {
        var ids = p.Library.Select(e => e.Id.Value).Concat(p.Clocks.Select(c => c.Id.Value)).Concat(p.Storyboard.Chapters.Select(e => e.Id.Value)).Concat(p.Tracks.Select(e => e.Id.Value)).Concat(p.Recordings.Select(e => e.Id.Value))
            .Concat(p.Productions.SelectMany(x => x.Pages.SelectMany(pg => pg.Elements.Select(e => e.Id.Value).Prepend(pg.Id.Value)).Prepend(x.Id.Value)))
            .Concat(p.Sources.Select(s => s.Id.Value)).Append(p.Id.Value).ToList();
        return ids.Count == ids.Distinct().Count();
    }
}
