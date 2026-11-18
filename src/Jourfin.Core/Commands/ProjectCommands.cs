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
        foreach (var e in project.Tracks) yield return e.Id.Value;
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
