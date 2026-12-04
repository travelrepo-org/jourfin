using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>
/// Creates a project in place of the blank document a new workspace starts with
/// (<see cref="Blank"/>). Undoing it gives the blank document back.
/// </summary>
/// <param name="Id">The new project's id.</param>
/// <param name="Title">Its name.</param>
/// <param name="Mode">The storage mode the user chose; there is no default.</param>
/// <param name="Created">When.</param>
/// <param name="CreatedWith">The application and version, such as <c>Jourfin 0.1.0</c>.</param>
/// <param name="AddedSource">The id of the implicit "Added files" source.</param>
public sealed record CreateProject(Id<Project> Id, string Title, StorageMode Mode, Instant Created, string CreatedWith, Id<MediaSource> AddedSource) : DocumentCommand
{
    /// <summary>The document before any project exists: no id, nothing in it.</summary>
    public static Project Blank { get; } = new()
    {
        Id = default,
        Title = "",
        Mode = StorageMode.Portable,
        Manifest = new Manifest { Format = Manifest.CurrentFormat, CreatedWith = "", Created = Instant.MinValue, Modified = Instant.MinValue },
    };

    /// <inheritdoc />
    public override string LabelKey => "Command.CreateProject";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document != Blank) return Invalid(DiagnosticCodes.ProjectExists, document.Id.Value);
        if (Id.IsEmpty || AddedSource.IsEmpty) return Invalid(DiagnosticCodes.DuplicateId, null);
        if (string.IsNullOrWhiteSpace(Title)) return Invalid(DiagnosticCodes.EmptyName, Id.Value);
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(Project.Create(Id, Title.Trim(), Mode, Created, CreatedWith, AddedSource), new DiscardProject(Id), Id.Value);
}

/// <summary>Turns a project that was just created back into the blank document. Only the inverse of <see cref="CreateProject"/>.</summary>
/// <param name="Id">The project's id.</param>
public sealed record DiscardProject(Id<Project> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.CreateProject";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        document.Id == Id ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) => Done(CreateProject.Blank,
        new CreateProject(Id, document.Title, document.Mode, document.Manifest.Created, document.Manifest.CreatedWith,
            document.Sources.First(s => s.Kind == SourceKind.Added).Id), Id.Value);
}

/// <summary>Renames the project.</summary>
/// <param name="Title">The new name.</param>
public sealed record SetProjectTitle(string Title) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RenameProject";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        string.IsNullOrWhiteSpace(Title) ? Invalid(DiagnosticCodes.EmptyName, document.Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Title = Title.Trim() }, new SetProjectTitle(document.Title), document.Id.Value);
}

/// <summary>
/// Records the project's storage mode. Moving originals in or out of the file is the format's job when the
/// project is saved; this is the decision.
/// </summary>
/// <param name="Mode">Portable or linked.</param>
public sealed record SetStorageMode(StorageMode Mode) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetStorageMode";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) => Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Mode = Mode }, new SetStorageMode(document.Mode), document.Id.Value);
}

/// <summary>Links a trip. Taking its snapshot is <c>Jourfin.Trip</c>'s job; this adds the link.</summary>
/// <param name="Trip">The link.</param>
/// <param name="Before">The link to put it before; null for the end.</param>
public sealed record AddTripLink(TripLink Trip, Id<TripLink>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.LinkTrip";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Trip.Id.Value) is { Count: > 0 } taken ? taken : Positions.CheckAdd(document.Trips, Trip, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Trips = Positions.Insert(document.Trips, Trip, Before?.Value) }, new RemoveTripLink(Trip.Id), Trip.Id.Value);
}

/// <summary>Unlinks a trip. Refused while chapters were derived from it.</summary>
/// <param name="Id">The link.</param>
public sealed record RemoveTripLink(Id<TripLink> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UnlinkTrip";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Trips, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        if (document.TripSnapshots.Any(s => s.Id == Id)) return Invalid(DiagnosticCodes.TripInUse, Id.Value, "snapshot");
        var chapters = document.Storyboard.Chapters.Where(c => c.Trip == Id).Select(c => c.Title.Value).ToList();
        return chapters.Count > 0 ? Invalid(DiagnosticCodes.TripInUse, Id.Value, string.Join(", ", chapters)) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (trips, removed, next) = Positions.Remove(document.Trips, Id.Value);
        return Done(document with { Trips = trips }, new AddTripLink(removed, next is { } n ? new Id<TripLink>(n) : null), Id.Value);
    }
}

/// <summary>
/// Changes what a trip link records: where the trip was last seen, its version, variant and remote, whether unsaved
/// changes were used, and how Jourfin follows it. The link keeps its id and place.
/// </summary>
/// <param name="Trip">The link as it is to be.</param>
public sealed record UpdateTripLink(TripLink Trip) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateFromTrip";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Trips, Trip.Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Trip.Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Trips.First(t => t.Id == Trip.Id);
        return Done(document with { Trips = document.Trips.Replace(t => t.Id == Trip.Id, _ => Trip) }, new UpdateTripLink(old), Trip.Id.Value);
    }
}

/// <summary>
/// Sets the snapshot of a linked trip, as linking and "Updated from trip" do, or removes it (null) before the link
/// goes. The inverse puts the previous snapshot back.
/// </summary>
/// <param name="Trip">The trip link.</param>
/// <param name="Snapshot">The new snapshot, or null.</param>
public sealed record SetTripSnapshot(Id<TripLink> Trip, TripSnapshot? Snapshot) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateFromTrip";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (Snapshot is not null && (Snapshot.Id != Trip || !Positions.Has(document.Trips, Trip.Value))) return Invalid(DiagnosticCodes.NotFound, Trip.Value);
        return Snapshot is null && document.TripSnapshots.All(s => s.Id != Trip) ? Invalid(DiagnosticCodes.NotFound, Trip.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var previous = document.TripSnapshots.FirstOrDefault(s => s.Id == Trip);
        var rest = document.TripSnapshots.Where(s => s.Id != Trip);
        var snapshots = (Snapshot is null ? rest : rest.Append(Snapshot)).OrderBy(s => s.Id.Value).ToValueList();
        return Done(document with { TripSnapshots = snapshots }, new SetTripSnapshot(Trip, previous), Trip.Value);
    }
}

/// <summary>Adds a media source, such as a folder.</summary>
/// <param name="Source">The source.</param>
/// <param name="Before">The source to put it before; null for the end.</param>
public sealed record AddSource(MediaSource Source, Id<MediaSource>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddSource";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Source.Id.Value) is { Count: > 0 } taken ? taken : Positions.CheckAdd(document.Sources, Source, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Sources = Positions.Insert(document.Sources, Source, Before?.Value) }, new RemoveSource(Source.Id), Source.Id.Value);
}

/// <summary>Removes a media source. Refused while library items come from it, and for the implicit "Added files".</summary>
/// <param name="Id">The source.</param>
public sealed record RemoveSource(Id<MediaSource> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveSource";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Sources, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        var count = document.Library.Count(m => m.Source == Id);
        return count > 0 || document.Sources.First(s => s.Id == Id).Kind == SourceKind.Added
            ? Invalid(DiagnosticCodes.SourceInUse, Id.Value, count.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (sources, removed, next) = Positions.Remove(document.Sources, Id.Value);
        return Done(document with { Sources = sources }, new AddSource(removed, next is { } n ? new Id<MediaSource>(n) : null), Id.Value);
    }
}

/// <summary>Adds many items to the library at the end, as one step: what an import does.</summary>
/// <param name="Items">The items, in order.</param>
public sealed record ImportMedia(ValueList<MediaItem> Items) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ImportMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        var ids = document.Library.Select(m => m.Id.Value).ToHashSet();
        foreach (var item in Items)
        {
            if (!ids.Add(item.Id.Value) || ProjectIds.CheckNew(document, item.Id.Value).Count > 0) return Invalid(DiagnosticCodes.DuplicateId, item.Id.Value);
            if (!Positions.Has(document.Sources, item.Source.Value)) return Invalid(DiagnosticCodes.NotFound, item.Source.Value);
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Library = document.Library.Concat(Items).ToValueList() }, new RemoveImportedMedia(Items.Select(i => i.Id).ToValueList()), [.. Items.Select(i => i.Id.Value)]);
}

/// <summary>Takes items an import added out of the library again (the undo of <see cref="ImportMedia"/>).</summary>
/// <param name="Ids">The items.</param>
public sealed record RemoveImportedMedia(ValueList<Id<MediaItem>> Ids) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ImportMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        foreach (var id in Ids)
        {
            if (!Positions.Has(document.Library, id.Value)) return Invalid(DiagnosticCodes.NotFound, id.Value);
            if (document.CannotRemove(id) is { } used) return [used];
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var gone = Ids.Select(i => i.Value).ToHashSet();
        var removed = document.Library.Where(m => gone.Contains(m.Id.Value)).ToValueList();
        return Done(document with { Library = document.Library.Where(m => !gone.Contains(m.Id.Value)).ToValueList() }, new ImportMedia(removed), [.. gone]);
    }
}

/// <summary>Says whether a photo or video is 360° (equirectangular) or flat; the answer survives every re-import.</summary>
/// <param name="Id">The item.</param>
/// <param name="Projection">The projection.</param>
public sealed record SetProjection(Id<MediaItem> Id, Projection Projection) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetProjection";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Library, Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var item = document.Library.First(m => m.Id == Id);
        var updated = item with { Projection = item.Projection.Override(Projection, Origin == CommandOrigin.Rebuild ? CommandOrigin.User : Origin) };
        return Done(document with { Library = document.Library.Select(m => m.Id == Id ? updated : m).ToValueList() }, new RestoreProjection(Id, item.Projection), Id.Value);
    }
}

/// <summary>Puts an item's projection back as it was, suggestion and all (the undo of <see cref="SetProjection"/>).</summary>
/// <param name="Id">The item.</param>
/// <param name="Projection">The projection as it was.</param>
public sealed record RestoreProjection(Id<MediaItem> Id, Suggested<Projection> Projection) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetProjection";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Library, Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var item = document.Library.First(m => m.Id == Id);
        return Done(document with { Library = document.Library.Select(m => m.Id == Id ? item with { Projection = Projection } : m).ToValueList() }, new RestoreProjection(Id, item.Projection), Id.Value);
    }
}

/// <summary>Adds an item to the library.</summary>
/// <param name="Media">The item.</param>
/// <param name="Before">The item to put it before; null for the end.</param>
public sealed record AddMedia(MediaItem Media, Id<MediaItem>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (ProjectIds.CheckNew(document, Media.Id.Value) is { Count: > 0 } taken) return taken;
        if (!Positions.Has(document.Sources, Media.Source.Value)) return Invalid(DiagnosticCodes.NotFound, Media.Source.Value);
        return Positions.CheckAdd(document.Library, Media, Before?.Value);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Library = Positions.Insert(document.Library, Media, Before?.Value) }, new RemoveMedia(Media.Id), Media.Id.Value);
}

/// <summary>
/// Takes an item out of the library. Refused while a page shows it or a chapter has chosen it; the
/// diagnostic says where. Chapters that only suggest it stop suggesting it.
/// </summary>
/// <param name="Id">The item.</param>
public sealed record RemoveMedia(Id<MediaItem> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Library, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        if (document.CannotRemove(Id) is { } used) return [used];
        var chapters = document.Storyboard.Chapters.Where(c => c.Media.Value.Contains(Id)).Select(c => c.Title.Value).ToList();
        return chapters.Count > 0 ? Invalid(DiagnosticCodes.MediaChosen, Id.Value, string.Join(", ", chapters)) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (library, removed, next) = Positions.Remove(document.Library, Id.Value);
        var restore = new List<DocumentCommand> { new AddMedia(removed, next is { } n ? new Id<MediaItem>(n) : null) };
        var chapters = document.Storyboard.Chapters;
        foreach (var chapter in chapters.Where(c => c.Candidates.Contains(Id)))
        {
            restore.Add(new SetChapterCandidates(chapter.Id, chapter.Candidates));
            chapters = chapters.Replace(c => c.Id == chapter.Id, c => c with { Candidates = c.Candidates.Where(m => m != Id).ToValueList() });
        }
        var inverse = restore.Count == 1 ? restore[0] : new CommandGroup(LabelKey, restore.ToValueList());
        return Done(document with { Library = library, Storyboard = document.Storyboard with { Chapters = chapters } }, inverse, Id.Value);
    }
}

/// <summary>Every id in a project, to keep ids unique across it.</summary>
internal static class ProjectIds
{
    public static IEnumerable<Guid> All(Project project)
    {
        yield return project.Id.Value;
        foreach (var e in project.Trips) yield return e.Id.Value;
        foreach (var e in project.Sources) yield return e.Id.Value;
        foreach (var e in project.Library) yield return e.Id.Value;
        foreach (var e in project.Tracks)
        {
            yield return e.Id.Value;
            foreach (var part in e.Parts) yield return part.Id;
        }
        foreach (var e in project.Recordings) yield return e.Id.Value;
        foreach (var e in project.Clocks) yield return e.Id.Value;
        foreach (var e in project.Storyboard.Chapters) yield return e.Id.Value;
        foreach (var e in project.Themes) yield return e.Id.Value;
        foreach (var e in project.Fonts) yield return e.Id.Value;
        foreach (var production in project.Productions)
        {
            yield return production.Id.Value;
            foreach (var page in production.Pages)
            {
                yield return page.Id.Value;
                foreach (var element in page.Elements) yield return element.Id.Value;
            }
        }
    }

    public static ValueList<Diagnostic> CheckNew(Project project, Guid id) =>
        id == Guid.Empty || All(project).Contains(id) ? [DiagnosticCodes.Error(DiagnosticCodes.DuplicateId, id)] : [];

    /// <summary>Every id inside a production, to check before adding it.</summary>
    public static IEnumerable<Guid> Inside(Production production) =>
        production.Pages.SelectMany(p => p.Elements.Select(e => e.Id.Value).Prepend(p.Id.Value)).Prepend(production.Id.Value);
}
