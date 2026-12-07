using Jourfin.Application.Story;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Media;

namespace Jourfin.Desktop;

/// <summary>The Storyboard (T05): suggested photos per chapter, moving them, merging and splitting chapters, and the first draft.</summary>
public sealed partial class ShellModel
{
    private readonly Dictionary<ContentHash, PhotoFeatures?> features = [];

    /// <summary>How "Rebuild suggestions" picks.</summary>
    public SuggestionOptions SuggestOptions { get; set; } = new();

    /// <summary>The photo focused on the Storyboard, and its chapter (null for "Not sorted yet").</summary>
    public (Guid Media, Guid? Chapter)? StoryPhoto { get; set; }

    /// <summary>A photo's sharpness and hash from its thumbnail, read once per session.</summary>
    /// <param name="item">The photo.</param>
    public PhotoFeatures? Features(MediaItem item)
    {
        if (features.TryGetValue(item.Hash, out var known)) return known;
        var path = Cache.ThumbnailPath(item.Hash, 256);
        PhotoFeatures? read = null;
        try
        {
            if (File.Exists(path)) read = PhotoFeatures.Of(File.ReadAllBytes(path));
        }
        catch (IOException)
        {
        }
        return features[item.Hash] = read;
    }

    /// <summary>A chapter's photos with scores and reasons, for the reasons on hover.</summary>
    /// <param name="chapter">The chapter.</param>
    public IReadOnlyList<ScoredPhoto> Scored(Chapter chapter) =>
        Workspace?.Document is { } d ? ChapterPhotos.Score(d, chapter, ChapterPhotos.Zones(d), Features, SuggestOptions) : [];

    /// <summary>A photo's reasons as one line: "Picked for: morning, Fushimi Inari Taisha, sharp".</summary>
    /// <param name="reasons">The reasons.</param>
    public string Reasons(IReadOnlyList<PhotoReason> reasons) =>
        Strings.Format("PickedFor", string.Join(", ", reasons.Select(r => r.Argument is null ? Strings[r.Key] : Strings.Format(r.Key, r.Argument))));

    /// <summary>"Rebuild suggestions": new photos for every chapter the person has not chosen photos for, new candidates for all.</summary>
    public void RebuildSuggestions()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        foreach (var command in ChapterPhotos.Rebuild(w.Document, Features, SuggestOptions)) Run(command);
    }

    /// <summary>Suggests photos once for chapters that never had any suggested, as when the Storyboard first opens.</summary>
    public void SuggestWhereMissing()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var zones = ChapterPhotos.Zones(w.Document);
        if (w.Document.Storyboard.Chapters.Any(c => c.Media.Suggestion is null && !c.Media.IsOverridden && ChapterPhotos.Members(w.Document, c, zones).Count > 0)) RebuildSuggestions();
    }

    /// <summary>Moves a photo between chapters or into "Not sorted yet".</summary>
    /// <param name="media">The photo.</param>
    /// <param name="from">Its chapter, or null.</param>
    /// <param name="to">The target chapter, or null for "Not sorted yet".</param>
    /// <param name="before">The photo to put it before, or null for the end.</param>
    public bool MovePhoto(Guid media, Guid? from, Guid? to, Guid? before = null)
    {
        if (from == to && before is null) return false;
        if (from == to && from is { } same)
        {
            // Reordering within one chapter.
            var chapter = Workspace!.Document.Storyboard.Chapters.First(c => c.Id.Value == same);
            var list = chapter.Media.Value.Where(m => m.Value != media).ToList();
            var at = before is { } b ? list.FindIndex(m => m.Value == b) : list.Count;
            list.Insert(at < 0 ? list.Count : at, new Id<MediaItem>(media));
            return Run(new SetChapterMedia(chapter.Id, list.ToValueList()));
        }
        var ok = Run(new MoveMediaToChapter(new Id<MediaItem>(media), from is { } f ? new Id<Chapter>(f) : null, to is { } t ? new Id<Chapter>(t) : null, before is { } p ? new Id<MediaItem>(p) : null));
        if (ok) StoryPhoto = (media, to);
        return ok;
    }

    /// <summary>Moves the focused photo to the chapter before or after its own, or up and down within it (the keyboard's way of dragging).</summary>
    /// <param name="columns">-1 or 1 to the chapter before or after; 0 to stay.</param>
    /// <param name="places">-1 or 1 earlier or later within the chapter.</param>
    public bool NudgePhoto(int columns, int places)
    {
        if (Workspace?.Document is not { } d || StoryPhoto is not { } focus) return false;
        var chapters = d.Storyboard.Chapters;
        if (columns != 0)
        {
            var index = focus.Chapter is { } c ? chapters.ToList().FindIndex(x => x.Id.Value == c) : chapters.Count;
            var target = index + columns;
            if (target < 0 || target > chapters.Count) return false;
            var result = MovePhoto(focus.Media, focus.Chapter, target == chapters.Count ? null : chapters[target].Id.Value);
            Refresh();
            return result;
        }
        if (focus.Chapter is not { } own) return false;
        var media = chapters.First(x => x.Id.Value == own).Media.Value.Select(m => m.Value).ToList();
        var at = media.IndexOf(focus.Media) + places;
        if (at < 0 || at >= media.Count) return false;
        media.Remove(focus.Media);
        media.Insert(at, focus.Media);
        var done = Run(new SetChapterMedia(new Id<Chapter>(own), media.Select(m => new Id<MediaItem>(m)).ToValueList()));
        Refresh();
        return done;
    }

    /// <summary>Merges a chapter with the next one.</summary>
    /// <param name="chapter">The chapter.</param>
    public bool MergeWithNext(Guid chapter)
    {
        var chapters = Workspace!.Document.Storyboard.Chapters;
        var index = chapters.ToList().FindIndex(c => c.Id.Value == chapter);
        return index >= 0 && index + 1 < chapters.Count && Run(new MergeChapters(chapters[index].Id, chapters[index + 1].Id));
    }

    /// <summary>Splits a chapter before one of its photos into a new chapter, asking for its title.</summary>
    /// <param name="chapter">The chapter.</param>
    /// <param name="at">The first photo of the new chapter.</param>
    public async Task SplitChapterAsync(Guid chapter, int at)
    {
        if (Workspace?.Document is not { } d || d.Storyboard.Chapters.FirstOrDefault(c => c.Id.Value == chapter) is not { } c) return;
        if (await Interaction.PromptAsync(Strings["SplitChapterTitle"], c.Title.Value) is not { Length: > 0 } title) return;
        Run(new SplitChapter(c.Id, at, Id<Chapter>.New(), title, ChapterPhotos.DaysFrom(d, c, at)));
    }

    /// <summary>Moves a chapter one place earlier or later.</summary>
    /// <param name="chapter">The chapter.</param>
    /// <param name="by">-1 or 1.</param>
    public bool MoveChapterBy(Guid chapter, int by)
    {
        var chapters = Workspace!.Document.Storyboard.Chapters;
        var index = chapters.ToList().FindIndex(c => c.Id.Value == chapter);
        var target = index + by;
        if (index < 0 || target < 0 || target >= chapters.Count) return false;
        // MoveChapter puts it before another chapter; after the last means before none.
        var before = by < 0 ? chapters[target].Id : target + 1 < chapters.Count ? chapters[target + 1].Id : (Id<Chapter>?)null;
        return Run(new MoveChapter(chapters[index].Id, before));
    }

    /// <summary>"Build a first draft": lays out the photo book from the storyboard, a new one or the first one there is, and opens it.</summary>
    public async Task BuildDraftAsync()
    {
        if (Workspace is not { ReadOnly: false } w) return;
        var into = w.Document.Productions.FirstOrDefault(p => p.Kind == ProductionKind.PhotoBook);
        var (commands, book) = FirstDraft.Build(Templates, w.Document, into?.Id, w.Document.Title, null, Built);
        if (commands.Count == 0)
        {
            Interaction.Toast(Strings["DraftUpToDate"]);
        }
        else if (!Run(new CommandGroup("Command.BuildDraft", commands)))
        {
            return;
        }
        OpenOutput(book.Value);
        await Task.CompletedTask;
    }
}
