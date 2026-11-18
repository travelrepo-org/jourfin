using Jourfin.Core.Model;

namespace Jourfin.Core.Commands;

/// <summary>Adds a production with whatever pages it already has.</summary>
/// <param name="Production">The production.</param>
/// <param name="Before">The production to put it before; null for the end.</param>
public sealed record AddProduction(Production Production, Id<Production>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddOutput";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (string.IsNullOrWhiteSpace(Production.Title)) return Invalid(DiagnosticCodes.EmptyName, Production.Id.Value);
        foreach (var id in ProjectIds.Inside(Production))
        {
            if (ProjectIds.CheckNew(document, id) is { Count: > 0 } taken) return taken;
        }
        return Positions.CheckAdd(document.Productions, Production, Before?.Value);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Productions = Positions.Insert(document.Productions, Production, Before?.Value) },
            new RemoveProduction(Production.Id), Production.Id.Value);
}

/// <summary>Removes a production and its pages. The library keeps every item it showed.</summary>
/// <param name="Id">The production.</param>
public sealed record RemoveProduction(Id<Production> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveOutput";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Productions, Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (productions, removed, next) = Positions.Remove(document.Productions, Id.Value);
        return Done(document with { Productions = productions },
            new AddProduction(removed, next is { } n ? new Id<Production>(n) : null), Id.Value);
    }
}

/// <summary>Renames a production.</summary>
/// <param name="Id">The production.</param>
/// <param name="Title">The new name.</param>
public sealed record RenameProduction(Id<Production> Id, string Title) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RenameOutput";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Productions, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        return string.IsNullOrWhiteSpace(Title) ? Invalid(DiagnosticCodes.EmptyName, Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Productions.First(p => p.Id == Id).Title;
        return Done(document with { Productions = document.Productions.Replace(p => p.Id == Id, p => p with { Title = Title.Trim() }) },
            new RenameProduction(Id, old), Id.Value);
    }
}

/// <summary>Moves a production in the list of outputs.</summary>
/// <param name="Id">The production.</param>
/// <param name="Before">The production to put it before; null for the end.</param>
public sealed record MoveProduction(Id<Production> Id, Id<Production>? Before) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.MoveOutput";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) => Positions.CheckMove(document.Productions, Id.Value, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (productions, oldNext) = Positions.Move(document.Productions, Id.Value, Before?.Value);
        return Done(document with { Productions = productions },
            new MoveProduction(Id, oldNext is { } n ? new Id<Production>(n) : null), Id.Value);
    }
}

/// <summary>Adds a chapter to the storyboard.</summary>
/// <param name="Chapter">The chapter.</param>
/// <param name="Before">The chapter to put it before; null for the end.</param>
public sealed record AddChapter(Chapter Chapter, Id<Chapter>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AddChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (ProjectIds.CheckNew(document, Chapter.Id.Value) is { Count: > 0 } taken) return taken;
        if (string.IsNullOrWhiteSpace(Chapter.Title.Value)) return Invalid(DiagnosticCodes.EmptyName, Chapter.Id.Value);
        foreach (var media in Chapter.Media.Value.Concat(Chapter.Candidates))
        {
            if (!Positions.Has(document.Library, media.Value)) return Invalid(DiagnosticCodes.NotFound, media.Value);
        }
        if (Chapter.Trip is { } trip && !Positions.Has(document.Trips, trip.Value)) return Invalid(DiagnosticCodes.NotFound, trip.Value);
        return Positions.CheckAdd(document.Storyboard.Chapters, Chapter, Before?.Value);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document.WithChapters(Positions.Insert(document.Storyboard.Chapters, Chapter, Before?.Value)),
            new RemoveChapter(Chapter.Id), Chapter.Id.Value);
}

/// <summary>Removes a chapter from the storyboard. Refused while pages belong to it.</summary>
/// <param name="Id">The chapter.</param>
public sealed record RemoveChapter(Id<Chapter> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Storyboard.Chapters, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        var outputs = document.Productions.Where(p => p.Pages.Any(page => page.Chapter == Id)).Select(p => p.Title).ToList();
        return outputs.Count > 0 ? Invalid(DiagnosticCodes.ChapterInUse, Id.Value, string.Join(", ", outputs)) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (chapters, removed, next) = Positions.Remove(document.Storyboard.Chapters, Id.Value);
        return Done(document.WithChapters(chapters), new AddChapter(removed, next is { } n ? new Id<Chapter>(n) : null), Id.Value);
    }
}

/// <summary>Gives a chapter a title by hand. Later suggestions are kept as history and do not replace it.</summary>
/// <param name="Id">The chapter.</param>
/// <param name="Title">The new title.</param>
public sealed record RenameChapter(Id<Chapter> Id, string Title) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RenameChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Storyboard.Chapters, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        if (string.IsNullOrWhiteSpace(Title)) return Invalid(DiagnosticCodes.EmptyName, Id.Value);
        return Origin == CommandOrigin.Rebuild ? Invalid(DiagnosticCodes.RebuildCannotOverride, Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Storyboard.Chapters.First(c => c.Id == Id).Title;
        return Done(document.WithChapters(document.Storyboard.Chapters.Replace(c => c.Id == Id, c => c with { Title = old.Override(Title.Trim(), Origin) })),
            new SetChapterTitle(Id, old), Id.Value);
    }
}

/// <summary>Sets a chapter's title state as a whole: value, suggestion and who overrode it. Used to undo a rename.</summary>
/// <param name="Id">The chapter.</param>
/// <param name="Title">The title state.</param>
public sealed record SetChapterTitle(Id<Chapter> Id, Suggested<string> Title) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RenameChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Storyboard.Chapters, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        return string.IsNullOrWhiteSpace(Title.Value) ? Invalid(DiagnosticCodes.EmptyName, Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Storyboard.Chapters.First(c => c.Id == Id).Title;
        return Done(document.WithChapters(document.Storyboard.Chapters.Replace(c => c.Id == Id, c => c with { Title = Title })),
            new SetChapterTitle(Id, old), Id.Value);
    }
}

/// <summary>Sets the media Jourfin suggests for a chapter. Suggestions only; what is chosen does not change.</summary>
/// <param name="Id">The chapter.</param>
/// <param name="Candidates">The suggested items, in order.</param>
public sealed record SetChapterCandidates(Id<Chapter> Id, ValueList<Id<MediaItem>> Candidates) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SuggestMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Storyboard.Chapters, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        foreach (var media in Candidates)
        {
            if (!Positions.Has(document.Library, media.Value)) return Invalid(DiagnosticCodes.NotFound, media.Value);
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Storyboard.Chapters.First(c => c.Id == Id).Candidates;
        return Done(document.WithChapters(document.Storyboard.Chapters.Replace(c => c.Id == Id, c => c with { Candidates = Candidates })),
            new SetChapterCandidates(Id, old), Id.Value);
    }
}

/// <summary>Moves a chapter in the storyboard.</summary>
/// <param name="Id">The chapter.</param>
/// <param name="Before">The chapter to put it before; null for the end.</param>
public sealed record MoveChapter(Id<Chapter> Id, Id<Chapter>? Before) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.MoveChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) => Positions.CheckMove(document.Storyboard.Chapters, Id.Value, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (chapters, oldNext) = Positions.Move(document.Storyboard.Chapters, Id.Value, Before?.Value);
        return Done(document.WithChapters(chapters), new MoveChapter(Id, oldNext is { } n ? new Id<Chapter>(n) : null), Id.Value);
    }
}

internal static class StoryboardEdits
{
    public static Project WithChapters(this Project project, ValueList<Chapter> chapters) =>
        project with { Storyboard = project.Storyboard with { Chapters = chapters } };
}

/// <summary>New proposals for one chapter. A null field leaves that part's suggestion as it is.</summary>
/// <param name="Chapter">The chapter.</param>
/// <param name="Title">A proposed title.</param>
/// <param name="Span">A proposed span.</param>
/// <param name="Media">A proposed choice of media.</param>
/// <param name="Region">A proposed map region.</param>
/// <param name="Candidates">Further media to suggest, replacing the current candidates.</param>
public sealed record ChapterProposal(
    Id<Chapter> Chapter,
    Suggestion<string>? Title = null,
    Suggestion<ChapterSpan>? Span = null,
    Suggestion<ValueList<Id<MediaItem>>>? Media = null,
    Suggestion<MapRegion>? Region = null,
    ValueList<Id<MediaItem>>? Candidates = null);

/// <summary>
/// Records new suggestions for chapters, as a rebuild or "Update from trip" makes them. Values nobody
/// overrode follow the new suggestions; overridden values stay and only their history changes.
/// </summary>
/// <param name="Proposals">The proposals, one per chapter.</param>
public sealed record ApplySuggestions(ValueList<ChapterProposal> Proposals) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateSuggestions";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        foreach (var proposal in Proposals)
        {
            if (!Positions.Has(document.Storyboard.Chapters, proposal.Chapter.Value)) return Invalid(DiagnosticCodes.NotFound, proposal.Chapter.Value);
            var media = (proposal.Media?.Value ?? []).Concat(proposal.Candidates ?? []);
            if (media.FirstOrDefault(m => !Positions.Has(document.Library, m.Value)) is { IsEmpty: false } missing) return Invalid(DiagnosticCodes.NotFound, missing.Value);
        }
        return Proposals.Select(p => p.Chapter).Distinct().Count() == Proposals.Count ? Valid : Invalid(DiagnosticCodes.DuplicateId, null);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var chapters = document.Storyboard.Chapters;
        var old = new List<Chapter>();
        foreach (var p in Proposals)
        {
            old.Add(chapters.First(c => c.Id == p.Chapter));
            chapters = chapters.Replace(c => c.Id == p.Chapter, c => c with
            {
                Title = p.Title is { } title ? c.Title.WithSuggestion(title) : c.Title,
                Span = p.Span is { } span ? c.Span.WithSuggestion(span) : c.Span,
                Media = p.Media is { } media ? c.Media.WithSuggestion(media) : c.Media,
                Region = p.Region is { } region ? c.Region.WithSuggestion(region) : c.Region,
                Candidates = p.Candidates ?? c.Candidates,
            });
        }
        return Done(document.WithChapters(chapters), new RestoreChapters(old.ToValueList()), [.. Proposals.Select(p => p.Chapter.Value)]);
    }
}

/// <summary>Puts chapters back exactly as they were, by id. Used to undo <see cref="ApplySuggestions"/>.</summary>
/// <param name="Chapters">The chapters as they were.</param>
public sealed record RestoreChapters(ValueList<Chapter> Chapters) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateSuggestions";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Chapters.FirstOrDefault(c => !Positions.Has(document.Storyboard.Chapters, c.Id.Value)) is { } missing ? Invalid(DiagnosticCodes.NotFound, missing.Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var chapters = document.Storyboard.Chapters;
        var old = Chapters.Select(c => chapters.First(x => x.Id == c.Id)).ToValueList();
        foreach (var chapter in Chapters) chapters = chapters.Replace(c => c.Id == chapter.Id, _ => chapter);
        return Done(document.WithChapters(chapters), new RestoreChapters(old), [.. Chapters.Select(c => c.Id.Value)]);
    }
}
