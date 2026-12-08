using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Core.Serialization;
using Jourfin.Tests.Generators;
using NodaTime;
using static Jourfin.Tests.Generators.SampleProjects;

namespace Jourfin.Tests.Core;

public sealed class CommandTests
{
    private static readonly Project Start = Japan();

    /// <summary>One valid example of every command type, applied to <see cref="Start"/> (or the blank document).</summary>
    public static TheoryData<string> Examples => [.. ExampleCommands().Keys];

    private static Recording Walk(int id, string name) => new()
    {
        Id = IdOf<Recording>(id),
        Name = "Nara Park",
        SourceName = name,
        SourceFormat = name[(name.LastIndexOf('.') + 1)..],
        Origins = [RecordingOrigin.Import(name)],
        JoinGroup = Suggested<Guid?>.Of(new Suggestion<Guid?>(IdOf<Recording>(912).Value, SuggestionBasis.Content, 0.7, "Suggestion.JoinRecordings")),
        Original = new ContentHash("sha256", new string((char)('a' + id % 6), 64)),
        Segments = [new RecordingSegment([new RecordedPoint(Instant.FromUtc(2027, 4, 8, 1, 0), 34.6851, 135.843, 100), new RecordedPoint(Instant.FromUtc(2027, 4, 8, 1, 1), 34.68523, 135.84289, 100.4)])],
    };

    private static Project WithWalks() => new ImportRecordings([Walk(910, "nara.gpx"), Walk(911, "nara.fit")]).Apply(Start).Document;

    private static readonly Instant WalkStart = Instant.FromUtc(2027, 4, 8, 1, 0);

    private static Track NaraTrack() => new()
    {
        Id = IdOf<Track>(920),
        Name = "Nara Park",
        Source = new TrackSource("recording", Recording: IdOf<Recording>(910)),
        Parts =
        [
            new RecordingPart { Id = IdOf<Track>(921).Value, Recording = IdOf<Recording>(910) },
            new DrawnPart { Id = IdOf<Track>(922).Value, Join = TrackJoin.Line, Waypoints = [new Waypoint(new GeoPosition(34.689, 135.8398))] },
            new LegPart { Id = IdOf<Track>(923).Value, Join = TrackJoin.Gap, Kind = "train", From = new LegEnd(Point: new GeoPosition(34.6851, 135.843)), To = new LegEnd(Point: new GeoPosition(34.9858, 135.7588)), Start = WalkStart.Plus(Duration.FromHours(2)), End = WalkStart.Plus(Duration.FromHours(3)) },
        ],
    };

    private static Project WithTrack() => new CreateTrack(NaraTrack()).Apply(WithWalks()).Document;

    private static Project WithTwoTracks() => new CreateTrack(NaraTrack() with { Id = IdOf<Track>(930), Name = "Back to Kyoto", Source = null, Parts = [new RecordingPart { Id = IdOf<Track>(931).Value, Recording = IdOf<Recording>(911) }] }).Apply(WithTrack()).Document;

    private static Dictionary<string, (Project Before, DocumentCommand Command)> ExampleCommands()
    {
        var kyoto = IdOf<Chapter>(20);
        var nara = IdOf<Chapter>(21);
        var book = IdOf<Production>(30);
        var calendar = new Production
        {
            Id = IdOf<Production>(31),
            Kind = ProductionKind.Calendar,
            Title = "Japan 2028",
            Unit = PageUnit.Millimetres,
            PageSize = new Size(297, 420),
            Calendar = new CalendarSettings(new YearMonth(2028, 1), 12, CalendarLayout.Month, IsoDayOfWeek.Monday, "de"),
        };
        var osaka = new Chapter { Id = IdOf<Chapter>(22), Title = Suggested<string>.Manual("Osaka") };
        var withCalendar = new AddProduction(calendar).Apply(Start).Document;
        var withOsaka = new AddChapter(osaka).Apply(Start).Document;
        var withClock = new SetCameraOffset("Tokyo camera", IdOf<ClockOffset>(60), Duration.FromHours(7), "Asia/Tokyo").Apply(Start).Document;
        var placed = new PlaceMedia([IdOf<MediaItem>(10)], new GeoPosition(34.9858, 135.7588)).Apply(Start).Document;
        var all = new (Project, DocumentCommand)[]
        {
            (CreateProject.Blank, new CreateProject(IdOf<Project>(1), "Spring in Japan", StorageMode.Linked, Created, "Jourfin 0.1.0", IdOf<MediaSource>(2))),
            (new CreateProject(IdOf<Project>(1), "Spring in Japan", StorageMode.Linked, Created, "Jourfin 0.1.0", IdOf<MediaSource>(2)).Apply(CreateProject.Blank).Document, new DiscardProject(IdOf<Project>(1))),
            (Start, new SetProjectTitle("Kyoto and Nara")),
            (Start, new SetStorageMode(StorageMode.Linked)),
            (Start, new AddTripLink(new TripLink { Id = IdOf<TripLink>(5), Path = "/trips/Autumn in Hamburg", Follow = TripFollow.Off }, IdOf<TripLink>(4))),
            (new AddTripLink(new TripLink { Id = IdOf<TripLink>(5), Path = "/trips/Autumn in Hamburg" }).Apply(Start).Document, new RemoveTripLink(IdOf<TripLink>(5))),
            (Start, new ImportRecordings([Walk(910, "nara.gpx"), Walk(911, "nara.fit")])),
            (WithWalks(), new RemoveImportedRecordings([IdOf<Recording>(910)])),
            (WithWalks(), new RemoveRecording(IdOf<Recording>(910))),
            (Start, new RestoreRecording(Walk(910, "nara.gpx"), null)),
            (WithWalks(), new ResolveDuplicate(IdOf<Recording>(911), IdOf<Recording>(910))),
            (WithWalks(), new KeepRecordingsSeparate(IdOf<Recording>(912).Value)),
            (WithWalks(), new SetRecordingOrigins(IdOf<Recording>(910), [RecordingOrigin.Import("nara.gpx"), RecordingOrigin.FromTrip(IdOf<TripLink>(4), IdOf<TripLink>(904).Value, "assets/sha256/aa/aa", "nara.gpx")])),
            (WithWalks(), new RestoreRecordings([Walk(910, "nara.gpx") with { Name = "Walk in Nara Park" }])),
            (WithWalks(), new CreateTrack(NaraTrack())),
            (WithTrack(), new RemoveTrack(IdOf<Track>(920))),
            (new RemoveTrack(IdOf<Track>(920)).Apply(WithTrack()).Document, new RestoreTrack(NaraTrack(), null, "recording:" + IdOf<Recording>(910))),
            (WithTrack(), new RemoveSuggestedTrack(IdOf<Track>(920))),
            (WithTrack(), new ReplaceTrack(NaraTrack() with { Name = "Nara Park and Todai-ji" })),
            (WithTrack(), new RenameTrack(IdOf<Track>(920), "Deer park")),
            (WithTrack(), new SetTrackKind(IdOf<Track>(920), "hike")),
            (WithTrack(), new SetTrackChapter(IdOf<Track>(920), IdOf<Chapter>(20))),
            (WithTrack(), new AddPart(IdOf<Track>(920), new RecordingPart { Id = IdOf<Track>(924).Value, Recording = IdOf<Recording>(911) }, IdOf<Track>(922).Value)),
            (WithTrack(), new RemovePart(IdOf<Track>(920), IdOf<Track>(922).Value)),
            (WithTrack(), new MovePart(IdOf<Track>(920), IdOf<Track>(923).Value, IdOf<Track>(921).Value)),
            (WithTrack(), new SetPartRange(IdOf<Track>(920), IdOf<Track>(921).Value, new TimeRange(WalkStart, WalkStart.Plus(Duration.FromMinutes(30))))),
            (WithTrack(), new CutRange(IdOf<Track>(920), IdOf<Track>(921).Value, new TimeRange(WalkStart.Plus(Duration.FromMinutes(10)), WalkStart.Plus(Duration.FromMinutes(20))))),
            (new CutRange(IdOf<Track>(920), IdOf<Track>(921).Value, new TimeRange(WalkStart.Plus(Duration.FromMinutes(10)), WalkStart.Plus(Duration.FromMinutes(20)))).Apply(WithTrack()).Document,
                new RestoreRange(IdOf<Track>(920), IdOf<Track>(921).Value, new TimeRange(WalkStart.Plus(Duration.FromMinutes(12)), WalkStart.Plus(Duration.FromMinutes(15))))),
            (WithTrack(), new MovePoint(IdOf<Track>(920), IdOf<Track>(921).Value, WalkStart, null, new GeoPosition(34.6852, 135.8431))),
            (WithTrack(), new RemovePoint(IdOf<Track>(920), IdOf<Track>(921).Value, WalkStart.Plus(Duration.FromMinutes(1)), null)),
            (WithTrack(), new SetWaypoints(IdOf<Track>(920), IdOf<Track>(922).Value, [new Waypoint(new GeoPosition(34.689, 135.8398), WalkStart.Plus(Duration.FromMinutes(40)), 110)])),
            (WithTrack(), new SetLeg(IdOf<Track>(920), IdOf<Track>(923).Value, new LegEnd(Point: new GeoPosition(34.6851, 135.843)), new LegEnd(Point: new GeoPosition(34.9858, 135.7588)), LegShape.Straight, null, null)),
            (WithTrack(), new ReversePart(IdOf<Track>(920), IdOf<Track>(921).Value)),
            (WithTrack(), new SetJoin(IdOf<Track>(920), IdOf<Track>(922).Value, TrackJoin.Gap)),
            (WithTrack(), new SortPartsByTime(IdOf<Track>(920))),
            (WithTrack(), new SetFilter(IdOf<Track>(920), TrackFilters.Default with { Smooth = SmoothStrength.Strong })),
            (WithTrack(), new DecidePause(IdOf<Track>(920), WalkStart.Plus(Duration.FromMinutes(5)), PauseAction.Trim)),
            (WithTrack(), new SetElevationOffset(IdOf<Track>(920), IdOf<Track>(921).Value, -4)),
            (WithTrack(), new SplitTrack(IdOf<Track>(920), WalkStart.Plus(Duration.FromSeconds(30)), IdOf<Track>(925), IdOf<Track>(926).Value)),
            (WithTwoTracks(), new JoinTracks(IdOf<Track>(920), IdOf<Track>(930))),
            (Start, new UpdateTripLink(new TripLink { Id = IdOf<TripLink>(4), Path = "/trips/Spring in Japan", Commit = "3f9c1e0", Variant = "main", Follow = TripFollow.Changes })),
            (Start, new SetTripSnapshot(IdOf<TripLink>(4), new TripSnapshot
            {
                Id = IdOf<TripLink>(4),
                Title = "Spring in Japan",
                Start = new LocalDate(2027, 4, 2),
                End = new LocalDate(2027, 4, 9),
                Zone = "Asia/Tokyo",
                People = [new TripPerson(IdOf<TripLink>(902).Value, "Alex")],
                Places = [new TripPlace(IdOf<TripLink>(903).Value, "Kegon Falls", null, 36.7383, 139.5014, "Asia/Tokyo")],
                Days = [new TripDay(new LocalDate(2027, 4, 5), [new TripItem(IdOf<TripLink>(904).Value, "Kegon Falls", "nature", "nature", "exact",
                    Instant.FromUtc(2027, 4, 5, 4, 30), Instant.FromUtc(2027, 4, 5, 6, 0), "Asia/Tokyo", new LocalDate(2027, 4, 5), IdOf<TripLink>(903).Value, [IdOf<TripLink>(902).Value], [], null)])],
            })),
            (Start, new AddSource(new MediaSource { Id = IdOf<MediaSource>(901), Kind = SourceKind.Folder, Name = "Kyoto", Root = "/home/alex/Pictures/Kyoto" })),
            (new AddSource(new MediaSource { Id = IdOf<MediaSource>(901), Kind = SourceKind.Folder, Name = "Kyoto" }).Apply(Start).Document, new RemoveSource(IdOf<MediaSource>(901))),
            (Start, new ImportMedia([Photo(16, IdOf<MediaSource>(3), "PXL_0001.jpg", null), Photo(17, IdOf<MediaSource>(3), "PXL_0002.jpg", null)])),
            (new ImportMedia([Photo(16, IdOf<MediaSource>(3), "PXL_0001.jpg", null)]).Apply(Start).Document, new RemoveImportedMedia([IdOf<MediaItem>(16)])),
            (Start, new SetProjection(IdOf<MediaItem>(10), Projection.Equirectangular)),
            (Start, new RestoreProjection(IdOf<MediaItem>(10), new Suggested<Projection>(Projection.Flat, new Suggestion<Projection>(Projection.Equirectangular, SuggestionBasis.Metadata, 0.5, "Suggestion.Panorama21")))),
            (Start, new AddMedia(Photo(15, IdOf<MediaSource>(3), "DSC01006.JPG", "Dotonbori at night"), IdOf<MediaItem>(10))),
            (Start, new RemoveMedia(IdOf<MediaItem>(13))),
            (Start, new AddProduction(calendar, book)),
            (withCalendar, new RemoveProduction(calendar.Id)),
            (Start, new RenameProduction(book, "Kyoto and Nara")),
            (withCalendar, new MoveProduction(calendar.Id, book)),
            (Start, new AddChapter(osaka, nara)),
            (withOsaka, new RemoveChapter(osaka.Id)),
            (Start, new RenameChapter(kyoto, "Temples of Kyoto")),
            (Start, new SetChapterTitle(kyoto, Suggested<string>.Manual("Kyoto", CommandOrigin.Assistant))),
            (Start, new SetChapterCandidates(nara, [IdOf<MediaItem>(13), IdOf<MediaItem>(10)])),
            (Start, new MoveChapter(nara, kyoto)),
            (Start, new ApplySuggestions([new ChapterProposal(kyoto, Title: new("Kyoto, Day 3 and 4", SuggestionBasis.Trip, 0.7, "Suggestion.ChapterFromTripDays"), Region: new(MapRegion.Fit with { Padding = 0.2 }, SuggestionBasis.Content, 1, "Suggestion.RegionFitted"), Candidates: [])])),
            (Start, new RestoreChapters([Start.Storyboard.Chapters[1] with { Notes = "Deer everywhere" }])),
            (Start, new AddPage(book, new Page { Id = IdOf<Page>(42), Chapter = nara, Template = "jourfin.pages.text" }, IdOf<Page>(41))),
            (Start, new RemovePage(IdOf<Page>(40))),
            (Start, new MovePage(IdOf<Page>(41), IdOf<Page>(40))),
            (Start, new AddElement(IdOf<Page>(41), new ShapeElement { Id = IdOf<Element>(55), Frame = new Rect(0, 170, 297, 40), Shape = "rect", Fill = "@accent-soft" }, IdOf<Element>(54))),
            (Start, new RemoveElement(IdOf<Element>(50))),
            (Start, new ReplaceElement(new PhotoElement { Id = IdOf<Element>(51), Slot = "right", Frame = new Rect(150, 10, 135, 95), Media = IdOf<MediaItem>(11), Crop = new Rect(0.1, 0, 0.8, 1), Transform = new PhotoTransform(-3, false, 1.2, null) })),
            (Start, new SetStill(IdOf<Element>(50), Duration.FromMilliseconds(2400))),
            (Start, new SetView(IdOf<Element>(51), new SphericalView(ViewMode.Planet, new ViewAngles(0, -90, 30), 270, []))),
            (Start, new SetInitialView(IdOf<MediaItem>(10), new ViewAngles(120, -10, 0))),
            (Start, new SetChapterMedia(nara, [IdOf<MediaItem>(12), IdOf<MediaItem>(10)])),
            (Start, new MoveMediaToChapter(IdOf<MediaItem>(11), null, nara, null)),
            (Start with { Productions = [] }, new MergeChapters(kyoto, nara)),
            (Start with { Productions = [] }, new SplitChapter(kyoto, 0, IdOf<Chapter>(990), "Arashiyama", [])),
            (Start, new ConfirmChapter(kyoto)),
            (Start, new SetProductionPages(book, [.. Start.Productions[0].Pages.Reverse()])),
            (Start, new UpdateMedia(IdOf<MediaItem>(10), "Fushimi Inari Taisha at dawn", "Orange gates up a hill", 4, ["shrine", "kyoto"])),
            (Start, new UpdateProduction(Start.Productions[0] with { Title = "Spring in Japan 2027", BleedMm = 5 })),
            (Start, new ReplaceMediaContent(Start.Library[0] with { Hash = ContentHash.Sha256(new string('a', 64)), Width = 4000, Height = 4000 })),
            (Start, new RestoreMediaContent(Start.Library[0] with { Width = 1200 }, Start.Productions)),
            (Start, new RelinkMedia(IdOf<MediaItem>(10), Start.Sources[0].Id, "2027/DSC01001.JPG")),
            (Start, new SetElementGroup([.. Start.Productions[0].Pages[0].Elements.Take(2).Select(e => e.Id)], Guid.Parse("0190f5a0-0000-7000-8000-000000000001"))),
            (Start, new AddFontFile(new FontFile { Id = IdOf<FontFile>(90), Family = "Caveat", Style = "Regular", Origin = FontOrigin.User, File = ContentHash.Sha256(new string('b', 64)) })),
            (Start with { Fonts = [new FontFile { Id = IdOf<FontFile>(91), Family = "Caveat", Style = "Regular", Origin = FontOrigin.User, File = ContentHash.Sha256(new string('b', 64)) }] }, new RemoveFontFile(IdOf<FontFile>(91))),
            (Start, new CommandGroup("Command.Rebuild", [new SetProjectTitle("Japan"), new RenameChapter(nara, "Deer of Nara")])),
            (Start, new ReplacePage(Start.Productions[0].Pages[0] with { Template = "jourfin.pages.photos", Elements = [.. Start.Productions[0].Pages[0].Elements.Skip(1)] })),
            (Start, new SetEmbeddedTemplates([new EmbeddedTemplate("jourfin.pages.text", [new TemplateFile("template.yaml", "id: jourfin.pages.text\nkind: page\n")])])),
            (Start, new SetCameraOffset("Tokyo camera", IdOf<ClockOffset>(60), Duration.FromHours(7), "Asia/Tokyo")),
            (Start, new AnchorPhoto(IdOf<MediaItem>(10), IdOf<ClockOffset>(61), Instant.FromUtc(2027, 4, 3, 0, 5))),
            (withClock, new RestoreClocks("Tokyo camera", [])),
            (Start, new PlaceMedia([IdOf<MediaItem>(10), IdOf<MediaItem>(11)], new GeoPosition(34.9858, 135.7588))),
            (placed, new ClearPlacement([IdOf<MediaItem>(10)])),
            (Start, new RestorePositions([new MediaPosition(IdOf<MediaItem>(11), null)])),
            (Start, new UpdateFusion([new ClockOffset { Id = IdOf<ClockOffset>(62), Camera = "Tokyo camera", Offset = Duration.Zero, Zone = "Asia/Tokyo", Basis = ClockBasis.Assumed }],
                [new FusedMedia(IdOf<MediaItem>(12), new CaptureTime(new LocalDateTime(2027, 4, 3, 9, 12), IdOf<ClockOffset>(62), Instant.FromUtc(2027, 4, 3, 0, 12), TimeConfidence.Hour, TimeBasis.LocalUncalibrated),
                    new TimelinePosition(34.6851, 135.843, null, Provenance.Inferred, 300))]) { Origin = CommandOrigin.Rebuild }),
        };
        return all.ToDictionary(e => e.Item2.GetType().Name, e => e);
    }

    [Fact]
    public void EveryCommandTypeHasAnExample()
    {
        var registered = typeof(DocumentCommand).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => a.DerivedType.Name).Order();
        Assert.Equal(registered, ExampleCommands().Keys.Order());
        var declared = typeof(DocumentCommand).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(DocumentCommand)) && !t.IsAbstract).Select(t => t.Name).Order();
        Assert.Equal(declared, registered);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void ApplyingTheInverseRestoresTheDocument(string name)
    {
        var (before, command) = ExampleCommands()[name];
        Assert.Empty(command.Validate(before));
        var applied = command.Apply(before);
        Assert.NotEqual(before, applied.Document);
        Assert.NotEmpty(applied.Touched);
        Assert.Equal(command.Origin, applied.Inverse.Origin);
        Assert.Empty(applied.Inverse.Validate(applied.Document));
        var reverted = applied.Inverse.Apply(applied.Document);
        Assert.Equal(before, reverted.Document);
        // The inverse of the inverse does what the command did.
        Assert.Equal(applied.Document, reverted.Inverse.Apply(before).Document);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void CommandsSurviveJson(string name)
    {
        var (before, command) = ExampleCommands()[name];
        var assistant = command with { Origin = CommandOrigin.Assistant };
        var json = JsonSerializer.Serialize<DocumentCommand>(assistant, CoreJson.Options);
        var back = JsonSerializer.Deserialize<DocumentCommand>(json, CoreJson.Options)!;
        Assert.Equal(assistant, back);
        Assert.Equal(assistant.Apply(before).Document, back.Apply(before).Document);
        Assert.DoesNotContain("\"index\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TheJsonFormNamesTheCommandAndUsesIds()
    {
        var json = JsonSerializer.Serialize<DocumentCommand>(new MovePage(IdOf<Page>(41), IdOf<Page>(40)), CoreJson.Options);
        Assert.Equal("""{"command":"move_page","id":"0195f36c-4d2c-7000-8000-000000000029","before":"0195f36c-4d2c-7000-8000-000000000028","origin":"user"}""", json);
    }

    [Fact]
    public void TheWholeProjectSurvivesJson()
    {
        var json = JsonSerializer.Serialize(Start, CoreJson.Options);
        Assert.Equal(Start, JsonSerializer.Deserialize<Project>(json, CoreJson.Options));
    }

    [Fact]
    public void AnythingUnknownSurvivesJson()
    {
        var extensions = new Extensions(
            [new UnknownField("acme", new UnknownMapping([new UnknownField("stars", new UnknownScalar("5"))]))],
            [new UnknownField("mood", new UnknownSequence([new UnknownScalar("calm", ScalarStyle.DoubleQuoted), new UnknownScalar(null)], Flow: true))]);
        var project = Start with { Extensions = extensions, Library = Start.Library.SetItem(0, Start.Library[0] with { Extensions = extensions }) };
        Assert.Equal(project, JsonSerializer.Deserialize<Project>(JsonSerializer.Serialize(project, CoreJson.Options), CoreJson.Options));
    }

    [Fact]
    public void AnInvalidCommandIsRefusedWithADiagnostic()
    {
        Assert.Equal(DiagnosticCodes.NotFound, Assert.Single(new RemovePage(IdOf<Page>(99)).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.DuplicateId, Assert.Single(new AddChapter(new Chapter { Id = IdOf<Chapter>(40), Title = Suggested<string>.Manual("Osaka") }).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.EmptyName, Assert.Single(new SetProjectTitle("  ").Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.ProjectExists, Assert.Single(new CreateProject(IdOf<Project>(9), "Osaka", StorageMode.Portable, Created, "Jourfin 0.1.0", IdOf<MediaSource>(8)).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.PositionNotFound, Assert.Single(new MoveChapter(IdOf<Chapter>(20), IdOf<Chapter>(99)).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.TripInUse, Assert.Single(new RemoveTripLink(IdOf<TripLink>(4)).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.ChapterInUse, Assert.Single(new RemoveChapter(IdOf<Chapter>(20)).Validate(Start)).Code);
        Assert.Equal(DiagnosticCodes.RebuildCannotOverride, Assert.Single((new RenameChapter(IdOf<Chapter>(20), "Kyoto") with { Origin = CommandOrigin.Rebuild }).Validate(Start)).Code);
    }

    [Fact]
    public void EveryDiagnosticCodeHasAMessageKey()
    {
        var codes = typeof(DiagnosticCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!);
        Assert.All(codes, code => Assert.True(DiagnosticCodes.MessageKeys.ContainsKey(code), code));
    }
}
