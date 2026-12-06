using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Tests.Generators;

/// <summary>
/// Projects built in code from Jourfold's sample trip "Spring in Japan": Alex and Sam, Tokyo, Nikko, Kyoto,
/// Nara and Osaka. Ids are fixed so failures are reproducible.
/// </summary>
public static class SampleProjects
{
    public static readonly Instant Created = Instant.FromUtc(2027, 3, 20, 9, 0);

    public static Id<T> IdOf<T>(int n) => new(new Guid($"0195f36c-4d2c-7000-8000-{n:x12}"));

    /// <summary>A project with a trip, two sources, four photos, two chapters and a photo book of two pages.</summary>
    public static Project Japan()
    {
        var added = IdOf<MediaSource>(2);
        var camera = IdOf<MediaSource>(3);
        var trip = IdOf<TripLink>(4);
        var project = Project.Create(IdOf<Project>(1), "Spring in Japan", StorageMode.Portable, Created, "Jourfin 0.1.0", added);
        var media = new[]
        {
            Photo(10, camera, "DSC01001.JPG", "Fushimi Inari Taisha in the morning"),
            Photo(11, camera, "DSC01002.JPG", "Arashiyama Bamboo Grove"),
            Photo(12, camera, "DSC01003.JPG", "Deer in Nara Park"),
            Photo(13, added, "IMG_0004.HEIC", null) with
            {
                Motion = new MotionClip(ContentHash.Sha256(113.ToString("x64")), "video/quicktime", Duration.FromMilliseconds(2900), Duration.FromMilliseconds(1500)),
            },
            Photo(14, camera, "CAM_0005.MP4", "Walking up to Kiyomizu-dera") with
            {
                Kind = MediaKind.Video,
                MediaType = "video/mp4",
                Width = 7680,
                Height = 3840,
                Duration = Duration.FromSeconds(42),
                FrameRate = 30,
                Audio = true,
                Projection = Suggested<Projection>.Of(new(Projection.Equirectangular, SuggestionBasis.Metadata, 1, "Suggestion.ProjectionFromMetadata")),
                InitialView = new ViewAngles(0, 0, 0),
            },
        };
        var kyoto = new Chapter
        {
            Id = IdOf<Chapter>(20),
            Title = Suggested<string>.Of(new Suggestion<string>("Kyoto", SuggestionBasis.Trip, 0.9, "Suggestion.ChapterFromTripDays")),
            Span = Suggested<ChapterSpan>.Of(new Suggestion<ChapterSpan>(new ChapterSpan([new LocalDate(2027, 4, 3), new LocalDate(2027, 4, 4)]), SuggestionBasis.Trip, 1, "Suggestion.ChapterFromTripDays")),
            Media = new Suggested<ValueList<Id<MediaItem>>>([media[0].Id, media[1].Id]),
            Candidates = [media[3].Id],
            Trip = trip,
        };
        var nara = new Chapter
        {
            Id = IdOf<Chapter>(21),
            Title = Suggested<string>.Manual("Nara"),
            Media = new Suggested<ValueList<Id<MediaItem>>>([media[2].Id]),
        };
        var book = new Production
        {
            Id = IdOf<Production>(30),
            Kind = ProductionKind.PhotoBook,
            Title = "Spring in Japan",
            Preset = "jourfin.presets.a4-landscape",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(297, 210),
            BleedMm = 3,
            Pages =
            [
                new Page
                {
                    Id = IdOf<Page>(40),
                    Chapter = kyoto.Id,
                    Template = "jourfin.pages.two-photos-map",
                    Elements =
                    [
                        new PhotoElement { Id = IdOf<Element>(50), Slot = "left", Frame = new Rect(12, 12, 130, 186), Media = media[0].Id, Caption = "{{media.caption}}" },
                        new PhotoElement { Id = IdOf<Element>(51), Slot = "right", Frame = new Rect(155, 12, 130, 90), Media = media[1].Id },
                        new MapElement { Id = IdOf<Element>(52), Slot = "map", Frame = new Rect(155, 108, 130, 90), Style = "jourfin.maps.outline", Layers = ["land", "track", "attribution"] },
                    ],
                },
                new Page
                {
                    Id = IdOf<Page>(41),
                    Chapter = nara.Id,
                    Elements =
                    [
                        new PhotoElement { Id = IdOf<Element>(53), Frame = new Rect(0, 0, 297, 210), Media = media[2].Id },
                        new TextElement { Id = IdOf<Element>(54), Frame = new Rect(12, 180, 200, 20), Text = "Day {{chapter.day_number}} · {{chapter.title}}", Style = new TextStyle("Plus Jakarta Sans", 600, 18, "@text") },
                    ],
                },
            ],
        };
        return project with
        {
            Trips = [new TripLink { Id = trip, Path = "/home/alex/Documents/Jourfold/Spring in Japan", Commit = "3f9c1e0", Variant = "main", Imported = Created }],
            Sources = [.. project.Sources, new MediaSource { Id = camera, Kind = SourceKind.Folder, Name = "Camera", Root = "/home/alex/Pictures/Japan 2027", Include = ["**/*.jpg"] }],
            Library = [.. media],
            Storyboard = new Storyboard([kyoto, nara]),
            Productions = [book, Slideshow(media[4].Id)],
        };
    }

    /// <summary>A slideshow with a moving 360° clip and a still from it.</summary>
    public static Production Slideshow(Id<MediaItem> video) => new()
    {
        Id = IdOf<Production>(32),
        Kind = ProductionKind.Slideshow,
        Title = "Kyoto in 360°",
        Unit = PageUnit.Pixels,
        PageSize = new Size(1920, 1080),
        Pages =
        [
            new Page
            {
                Id = IdOf<Page>(46),
                Duration = Duration.FromSeconds(8),
                Elements =
                [
                    new VideoElement
                    {
                        Id = IdOf<Element>(61),
                        Frame = new Rect(0, 0, 1920, 1080),
                        Media = video,
                        Clip = new ClipRange(Duration.FromSeconds(12), Duration.FromSeconds(20)),
                        Volume = 0.5,
                        Still = Duration.FromSeconds(14),
                        View = new SphericalView(ViewMode.Flat, new ViewAngles(120, -10, 0), 75,
                            [new ViewKeyframe(0, new ViewAngles(120, -10, 0), 75), new ViewKeyframe(1, new ViewAngles(200, 0, 0), 90, "ease-in-out")]),
                    },
                ],
            },
            new Page
            {
                Id = IdOf<Page>(47),
                Duration = Duration.FromSeconds(5),
                Elements = [new PhotoElement { Id = IdOf<Element>(62), Frame = new Rect(0, 0, 1920, 1080), Media = video, Still = Duration.FromSeconds(30), View = new SphericalView(ViewMode.Planet, default, 140, []) }],
            },
        ],
    };

    public static MediaItem Photo(int n, Id<MediaSource> source, string name, string? caption) => new()
    {
        Id = IdOf<MediaItem>(n),
        Kind = MediaKind.Photo,
        Hash = ContentHash.Sha256(n.ToString("x64")),
        Name = name,
        MediaType = name.EndsWith(".HEIC", StringComparison.Ordinal) ? "image/heic" : "image/jpeg",
        Source = source,
        SourceRef = name,
        Width = 6000,
        Height = 4000,
        Caption = caption,
        Camera = n % 2 == 0 ? "Tokyo camera" : null,
        Taken = new CaptureTime(new LocalDateTime(2027, 4, 3, 9, 0).PlusMinutes(n), null, null, TimeConfidence.Exact, TimeBasis.LocalUncalibrated),
        Position = new TimelinePosition(34.9671, 135.7727, null, Provenance.Measured, 10),
    };
}
