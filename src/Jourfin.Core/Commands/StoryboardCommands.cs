using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>
/// Sets the photos of a chapter by hand, in order (T05): choosing, removing and reordering. From then on the chapter's
/// photos are the person's; "Rebuild suggestions" changes only its candidates and the suggestion kept as history.
/// </summary>
/// <param name="Id">The chapter.</param>
/// <param name="Media">The photos, in order.</param>
public sealed record SetChapterMedia(Id<Chapter> Id, ValueList<Id<MediaItem>> Media) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetChapterMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Storyboard.Chapters, Id.Value)) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        if (Media.FirstOrDefault(m => !Positions.Has(document.Library, m.Value)) is { IsEmpty: false } missing) return Invalid(DiagnosticCodes.NotFound, missing.Value);
        if (Media.Distinct().Count() != Media.Count) return Invalid(DiagnosticCodes.DuplicateId, Id.Value);
        return Origin == CommandOrigin.Rebuild ? Invalid(DiagnosticCodes.RebuildCannotOverride, Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Storyboard.Chapters.First(c => c.Id == Id);
        var chosen = Media.ToHashSet();
        var updated = old with
        {
            Media = old.Media.Override(Media, Origin),
            Candidates = old.Candidates.Where(c => !chosen.Contains(c)).ToValueList(),
        };
        return Done(document.WithChapters(document.Storyboard.Chapters.Replace(c => c.Id == Id, _ => updated)), new RestoreChapters([old]), Id.Value);
    }
}

/// <summary>
/// Moves a photo into a chapter, out of another chapter or out of "Not sorted yet" (T05): drag between columns. Both
/// chapters' photos become the person's.
/// </summary>
/// <param name="Media">The photo.</param>
/// <param name="From">The chapter it leaves, or null when it was not in one.</param>
/// <param name="To">The chapter it joins, or null to take it out ("Not sorted yet").</param>
/// <param name="Before">The photo in the target chapter to put it before; null for the end.</param>
public sealed record MoveMediaToChapter(Id<MediaItem> Media, Id<Chapter>? From, Id<Chapter>? To, Id<MediaItem>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.MoveMediaToChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (!Positions.Has(document.Library, Media.Value)) return Invalid(DiagnosticCodes.NotFound, Media.Value);
        foreach (var chapter in new[] { From, To }.OfType<Id<Chapter>>())
        {
            if (!Positions.Has(document.Storyboard.Chapters, chapter.Value)) return Invalid(DiagnosticCodes.NotFound, chapter.Value);
        }
        if (From is { } from && !document.Storyboard.Chapters.First(c => c.Id == from).Media.Value.Contains(Media)) return Invalid(DiagnosticCodes.NotFound, Media.Value);
        if (To is { } to && Before is { } before && !document.Storyboard.Chapters.First(c => c.Id == to).Media.Value.Contains(before)) return Invalid(DiagnosticCodes.PositionNotFound, before.Value);
        return From is null && To is null ? Invalid(DiagnosticCodes.NotFound, Media.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var chapters = document.Storyboard.Chapters;
        var old = new[] { From, To }.OfType<Id<Chapter>>().Distinct().Select(id => chapters.First(c => c.Id == id)).ToValueList();
        if (From is { } from)
        {
            chapters = chapters.Replace(c => c.Id == from, c => c with { Media = c.Media.Override(c.Media.Value.Where(m => m != Media).ToValueList(), Origin) });
        }
        if (To is { } to)
        {
            chapters = chapters.Replace(c => c.Id == to, c =>
            {
                var list = c.Media.Value.Where(m => m != Media).ToList();
                var at = Before is { } b ? list.IndexOf(b) : -1;
                list.Insert(at < 0 ? list.Count : at, Media);
                return c with { Media = c.Media.Override(list.ToValueList(), Origin), Candidates = c.Candidates.Where(m => m != Media).ToValueList() };
            });
        }
        return Done(document.WithChapters(chapters), new RestoreChapters(old), [Media.Value, .. old.Select(c => c.Id.Value)]);
    }
}

/// <summary>
/// Merges a chapter into another (T05): its photos follow the first's, its days join the first's, and it goes. Refused
/// while pages belong to the chapter that goes.
/// </summary>
/// <param name="Into">The chapter that stays.</param>
/// <param name="Other">The chapter merged into it.</param>
public sealed record MergeChapters(Id<Chapter> Into, Id<Chapter> Other) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.MergeChapters";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (Into == Other) return Invalid(DiagnosticCodes.DuplicateId, Into.Value);
        if (!Positions.Has(document.Storyboard.Chapters, Into.Value)) return Invalid(DiagnosticCodes.NotFound, Into.Value);
        return new RemoveChapter(Other).Validate(document);
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var chapters = document.Storyboard.Chapters;
        var into = chapters.First(c => c.Id == Into);
        var other = chapters.First(c => c.Id == Other);
        var index = chapters.ToList().IndexOf(other);
        var next = index + 1 < chapters.Count ? chapters[index + 1].Id : (Id<Chapter>?)null;
        var media = into.Media.Value.Concat(other.Media.Value.Where(m => !into.Media.Value.Contains(m))).ToValueList();
        var days = into.Span.Value.Days.Concat(other.Span.Value.Days).Distinct().Order().ToValueList();
        var span = into.Span.Value with
        {
            Days = days,
            From = Min(into.Span.Value.From, other.Span.Value.From),
            To = Max(into.Span.Value.To, other.Span.Value.To),
        };
        var merged = into with
        {
            Media = into.Media.Override(media, Origin),
            Span = days.SequenceEqual(into.Span.Value.Days) && span == into.Span.Value ? into.Span : into.Span.Override(span, Origin),
            Candidates = into.Candidates.Concat(other.Candidates).Where(m => !media.Contains(m)).Distinct().ToValueList(),
            Notes = string.Join("\n\n", new[] { into.Notes, other.Notes }.Where(n => n.Length > 0)),
        };
        chapters = chapters.Replace(c => c.Id == Into, _ => merged).Where(c => c.Id != Other).ToValueList();
        var inverse = new CommandGroup(LabelKey, [new AddChapter(other, next), new RestoreChapters([into])]);
        return Done(document.WithChapters(chapters), inverse, Into.Value, Other.Value);
    }

    private static Instant? Min(Instant? a, Instant? b) => a is null ? b : b is null ? a : a < b ? a : b;

    private static Instant? Max(Instant? a, Instant? b) => a is null ? b : b is null ? a : a > b ? a : b;
}

/// <summary>
/// Splits a chapter (T05): the photos from a position on, and the days given, go to a new chapter right after it. The
/// caller says which days go, because which day a photo belongs to depends on where the trip was.
/// </summary>
/// <param name="Id">The chapter.</param>
/// <param name="At">The first photo that goes to the new chapter.</param>
/// <param name="NewId">The new chapter's id.</param>
/// <param name="Title">The new chapter's title.</param>
/// <param name="Days">The days that go with it; the chapter keeps the others.</param>
public sealed record SplitChapter(Id<Chapter> Id, int At, Id<Chapter> NewId, string Title, ValueList<LocalDate> Days) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SplitChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Storyboard.Chapters.FirstOrDefault(c => c.Id == Id) is not { } chapter) return Invalid(DiagnosticCodes.NotFound, Id.Value);
        if (ProjectIds.CheckNew(document, NewId.Value) is { Count: > 0 } taken) return taken;
        if (string.IsNullOrWhiteSpace(Title)) return Invalid(DiagnosticCodes.EmptyName, NewId.Value);
        if (At < 0 || At > chapter.Media.Value.Count) return Invalid(DiagnosticCodes.OutOfRange, Id.Value);
        if (Days.Any(d => !chapter.Span.Value.Days.Contains(d))) return Invalid(DiagnosticCodes.OutOfRange, Id.Value);
        return At == 0 && Days.Count == chapter.Span.Value.Days.Count && Days.Count > 0 ? Invalid(DiagnosticCodes.OutOfRange, Id.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var chapters = document.Storyboard.Chapters;
        var old = chapters.First(c => c.Id == Id);
        var media = old.Media.Value;
        var keep = old.Span.Value.Days.Where(d => !Days.Contains(d)).ToValueList();
        var first = old with
        {
            Media = old.Media.Override(media.Take(At).ToValueList(), Origin),
            Span = Days.Count == 0 ? old.Span : old.Span.Override(old.Span.Value with { Days = keep, From = null, To = null }, Origin),
        };
        var second = new Chapter
        {
            Id = NewId,
            Title = Suggested<string>.Manual(Title.Trim(), Origin),
            Span = Days.Count == 0 ? new(ChapterSpan.None) : Suggested<ChapterSpan>.Manual(new ChapterSpan(Days.Order().ToValueList()), Origin),
            Media = Suggested<ValueList<Id<MediaItem>>>.Manual(media.Skip(At).ToValueList(), Origin),
            Region = old.Region,
            Trip = old.Trip,
        };
        var index = chapters.ToList().IndexOf(old);
        var next = index + 1 < chapters.Count ? chapters[index + 1].Id.Value : (Guid?)null;
        chapters = Positions.Insert(chapters.Replace(c => c.Id == Id, _ => first), second, next);
        var inverse = new CommandGroup(LabelKey, [new RemoveChapter(NewId), new RestoreChapters([old])]);
        return Done(document.WithChapters(chapters), inverse, Id.Value, NewId.Value);
    }
}

/// <summary>Takes a chapter's suggested title, days and photos as the person's own (T05): its "suggested" markers go.</summary>
/// <param name="Id">The chapter.</param>
public sealed record ConfirmChapter(Id<Chapter> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ConfirmChapter";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Storyboard.Chapters, Id.Value) ? Invalid(DiagnosticCodes.NotFound, Id.Value)
        : Origin == CommandOrigin.Rebuild ? Invalid(DiagnosticCodes.RebuildCannotOverride, Id.Value) : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Storyboard.Chapters.First(c => c.Id == Id);
        static Suggested<T> Keep<T>(Suggested<T> s, CommandOrigin by) => s.IsOverridden ? s : s.Override(s.Value, by);
        var confirmed = old with { Title = Keep(old.Title, Origin), Span = Keep(old.Span, Origin), Media = Keep(old.Media, Origin) };
        return Done(document.WithChapters(document.Storyboard.Chapters.Replace(c => c.Id == Id, _ => confirmed)), new RestoreChapters([old]), Id.Value);
    }
}

/// <summary>
/// Sets all pages of a production at once, in order (T05): what "Build a first draft" makes of it, new pages, rebuilt
/// ones and the person's edited ones together. New pages and elements must have new ids.
/// </summary>
/// <param name="Production">The production.</param>
/// <param name="Pages">The pages, in order.</param>
public sealed record SetProductionPages(Id<Production> Production, ValueList<Page> Pages) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.BuildDraft";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Productions.FirstOrDefault(p => p.Id == Production) is not { } production) return Invalid(DiagnosticCodes.NotFound, Production.Value);
        if (Pages.Select(p => p.Id).Distinct().Count() != Pages.Count) return Invalid(DiagnosticCodes.DuplicateId, Production.Value);
        var mine = production.Pages.SelectMany(p => p.Elements.Select(e => e.Id.Value).Prepend(p.Id.Value)).ToHashSet();
        foreach (var page in Pages)
        {
            foreach (var id in page.Elements.Select(e => e.Id.Value).Prepend(page.Id.Value).Where(id => !mine.Contains(id)))
            {
                if (ProjectIds.CheckNew(document, id) is { Count: > 0 } taken) return taken;
            }
            if (page.Chapter is { } chapter && !Positions.Has(document.Storyboard.Chapters, chapter.Value)) return Invalid(DiagnosticCodes.NotFound, chapter.Value);
            if (page.Elements.OfType<MediaElement>().FirstOrDefault(e => e.Media is { } m && !Positions.Has(document.Library, m.Value)) is { } missing)
            {
                return Invalid(DiagnosticCodes.NotFound, missing.Media!.Value.Value);
            }
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Productions.First(p => p.Id == Production).Pages;
        return Done(document.WithPages(Production, _ => Pages), new SetProductionPages(Production, old), [Production.Value, .. Pages.Select(p => p.Id.Value), .. old.Select(p => p.Id.Value)]);
    }
}
