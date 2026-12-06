using CsCheck;
using NodaTime;
using Size = Jourfin.Core.Size;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;

namespace Jourfin.Tests.Generators;

/// <summary>
/// One step of a random edit session. The numbers pick a command and its targets in whatever document the
/// session has reached, so a sequence stays meaningful as it shrinks. Some steps make commands the bus
/// refuses (removing a used photo, for example); that is part of what is tested.
/// </summary>
public sealed record Op(int Kind, int A, int B, Guid NewId, string Text);

public static class CommandGen
{
    public const int Kinds = 26;

    private static readonly string[] Names =
    [
        "Tokyo", "Nikko", "Kyoto", "Nara", "Osaka", "Arashiyama Bamboo Grove", "Fushimi Inari Taisha",
        "Spring in Japan", "Toshogu Shrine", "Dotonbori",
    ];

    public static readonly Gen<Op> Op =
        Gen.Select(Gen.Int[0, Kinds - 1], Gen.Int[0, 50], Gen.Int[0, 50], Gen.Guid, Gen.Int[0, Names.Length - 1],
            (kind, a, b, id, name) => new Op(kind, a, b, id, Names[name]));

    public static readonly Gen<List<Op>> Session = Op.List[0, 40];

    /// <summary>The command a step stands for in this document.</summary>
    public static DocumentCommand Make(Project doc, Op op)
    {
        var library = doc.Library;
        var productions = doc.Productions;
        var chapters = doc.Storyboard.Chapters;
        var pages = productions.SelectMany(p => p.Pages).ToList();
        var elements = pages.SelectMany(p => p.Elements).ToList();
        T? Pick<T>(IReadOnlyList<T> list, int n) where T : class => list.Count == 0 ? null : list[n % list.Count];
        Id<T>? Before<T>(IReadOnlyList<IEntity> list, int n) => n % (list.Count + 1) is var i && i < list.Count ? new Id<T>(list[i].Key) : null;
        var origin = op.B % 7 == 0 ? CommandOrigin.Assistant : CommandOrigin.User;

        DocumentCommand command = op.Kind switch
        {
            0 => new SetProjectTitle(op.Text),
            1 => new SetStorageMode(op.A % 2 == 0 ? StorageMode.Portable : StorageMode.Linked),
            2 => new AddTripLink(new TripLink { Id = new(op.NewId), Path = $"/trips/{op.Text}" }, Before<TripLink>(doc.Trips.Cast<IEntity>().ToList(), op.B)),
            3 => Pick(doc.Trips, op.A) is { } trip ? new RemoveTripLink(trip.Id) : new RemoveTripLink(new(op.NewId)),
            4 => new AddMedia(SampleProjects.Photo(0, doc.Sources[op.B % doc.Sources.Count].Id, $"{op.Text}.JPG", op.Text) with { Id = new(op.NewId) },
                Before<MediaItem>(library.Cast<IEntity>().ToList(), op.A)),
            5 => Pick(library, op.A) is { } media ? new RemoveMedia(media.Id) : new RemoveMedia(new(op.NewId)),
            6 => new AddProduction(new Production
            {
                Id = new(op.NewId),
                Kind = (op.A % 4) switch { 0 => ProductionKind.PhotoBook, 1 => ProductionKind.Slideshow, 2 => ProductionKind.Video, _ => ProductionKind.Calendar },
                Title = op.Text,
                Unit = op.A % 2 == 0 ? PageUnit.Millimetres : PageUnit.Pixels,
                PageSize = new Size(297, 210),
            }, Before<Production>(productions.Cast<IEntity>().ToList(), op.B)),
            7 => Pick(productions, op.A) is { } production ? new RemoveProduction(production.Id) : new RemoveProduction(new(op.NewId)),
            8 => Pick(productions, op.A) is { } renamed ? new RenameProduction(renamed.Id, op.Text) : new RenameProduction(new(op.NewId), op.Text),
            9 => Pick(productions, op.A) is { } moved ? new MoveProduction(moved.Id, Before<Production>(productions.Cast<IEntity>().ToList(), op.B)) : new MoveProduction(new(op.NewId), null),
            10 => new AddChapter(new Chapter
            {
                Id = new(op.NewId),
                Title = op.A % 2 == 0 ? Suggested<string>.Manual(op.Text) : Suggested<string>.Of(new(op.Text, SuggestionBasis.Clustering, 0.5, "Suggestion.ChapterFromClustering")),
                Media = new([.. library.Take(op.B % 3).Select(m => m.Id)]),
            }, Before<Chapter>(chapters.Cast<IEntity>().ToList(), op.B)),
            11 => Pick(chapters, op.A) is { } chapter ? new RemoveChapter(chapter.Id) : new RemoveChapter(new(op.NewId)),
            12 => Pick(chapters, op.A) is { } titled ? new RenameChapter(titled.Id, op.Text) : new RenameChapter(new(op.NewId), op.Text),
            13 => Pick(chapters, op.A) is { } suggested ? new SetChapterCandidates(suggested.Id, [.. library.Skip(op.B % 3).Select(m => m.Id)]) : new SetChapterCandidates(new(op.NewId), []),
            14 => Pick(chapters, op.A) is { } reordered ? new MoveChapter(reordered.Id, Before<Chapter>(chapters.Cast<IEntity>().ToList(), op.B)) : new MoveChapter(new(op.NewId), null),
            15 => Pick(productions, op.A) is { } target
                ? new AddPage(target.Id, new Page { Id = new(op.NewId), Chapter = Pick(chapters, op.B)?.Id }, Before<Page>(target.Pages.Cast<IEntity>().ToList(), op.B))
                : new AddPage(new(op.NewId), new Page { Id = new(op.NewId) }),
            16 => Pick(pages, op.A) is { } page ? new RemovePage(page.Id) : new RemovePage(new(op.NewId)),
            17 => Pick(pages, op.A) is { } shifted ? new MovePage(shifted.Id, Before<Page>(doc.ProductionPages(shifted.Id), op.B)) : new MovePage(new(op.NewId), null),
            18 => Pick(pages, op.A) is { } onto
                ? new AddElement(onto.Id, op.B % 2 == 0
                    ? new PhotoElement { Id = new(op.NewId), Frame = new Rect(op.A, op.B, 100, 80), Media = Pick(library, op.B)?.Id }
                    : new TextElement { Id = new(op.NewId), Frame = new Rect(op.A, op.B, 100, 20), Text = op.Text, Style = new TextStyle("Plus Jakarta Sans", 400, 12, "@text") },
                    Before<Element>(onto.Elements.Cast<IEntity>().ToList(), op.B))
                : new AddElement(new(op.NewId), new ShapeElement { Id = new(op.NewId), Frame = default, Shape = "rect" }),
            19 => Pick(elements, op.A) is { } element ? new RemoveElement(element.Id) : new RemoveElement(new(op.NewId)),
            21 => Pick(chapters, op.A) is { } proposed
                ? new ApplySuggestions([new ChapterProposal(proposed.Id, Title: new(op.Text, SuggestionBasis.Trip, 0.6, "Suggestion.ChapterFromTripDays"), Candidates: [.. library.Take(op.B % 2).Select(m => m.Id)])])
                : new ApplySuggestions([new ChapterProposal(new(op.NewId))]),
            22 => new PlaceMedia([.. library.Skip(op.A % 3).Take(1 + op.B % 2).Select(m => m.Id)], new GeoPosition(34.9 + op.A * 0.001, 135.7 + op.B * 0.001)),
            23 => library.Where(m => m.Position is { Provenance: Provenance.Manual }).Select(m => m.Id).ToValueList() is { Count: > 0 } placed
                ? new ClearPlacement(placed) : new ClearPlacement([new(op.NewId)]),
            24 => new SetCameraOffset(Names[op.A % 3] + " camera", new(op.NewId), op.B % 4 == 0 ? null : Duration.FromMinutes(op.B * 15 - 300), op.A % 2 == 0 ? "Asia/Tokyo" : null),
            25 => Pick(library.Where(m => m.Camera is not null && m.Taken?.Wall is not null).ToList(), op.A) is { } anchored
                ? new AnchorPhoto(anchored.Id, new(op.NewId), op.B % 5 == 0 ? null : Instant.FromUtc(2027, 4, 3, 0, 0) + Duration.FromMinutes(op.B * 7))
                : new AnchorPhoto(new(op.NewId), new(op.NewId), null),
            _ => new CommandGroup("Command.Rebuild", [new SetProjectTitle(op.Text), new SetStorageMode(StorageMode.Linked)]),
        };
        return command with { Origin = origin };
    }

    private static List<IEntity> ProductionPages(this Project doc, Id<Page> page) =>
        doc.Productions.First(p => p.Pages.Any(x => x.Id == page)).Pages.Cast<IEntity>().ToList();
}
