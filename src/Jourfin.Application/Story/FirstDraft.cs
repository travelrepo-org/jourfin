using System.Security.Cryptography;
using System.Text;
using Jourfin.Application.Templates;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo.Tracks;
using Jourfin.Templates;

namespace Jourfin.Application.Story;

/// <summary>How the first draft lays out a book.</summary>
/// <param name="Preset">The preset of a new photo book.</param>
/// <param name="PhotosPerPage">Photos per photo page, 1 to 4.</param>
public sealed record DraftOptions(string Preset = "jourfin.presets.a4-landscape", int PhotosPerPage = 3);

/// <summary>
/// "Build a first draft" (T05, JOURFIN_UX §4): a photo book from the storyboard, a cover, per chapter an opener and
/// photo pages, and a trip summary when there is a trip or a track, all filled from the templates. Without times or a
/// trip it lays out the chapters in the person's order, and the photos in no chapter as a last group. Pages have ids
/// derived from their place in the draft, so a second run rebuilds the pages nobody edited, adds and removes draft
/// pages as the storyboard changed, and leaves edited pages and pages added by hand where they are.
/// </summary>
public static class FirstDraft
{
    /// <summary>The commands for a draft, and the production they build.</summary>
    /// <param name="catalog">The templates.</param>
    /// <param name="project">The project.</param>
    /// <param name="into">The photo book to build into, or null for a new one.</param>
    /// <param name="title">The new book's title.</param>
    /// <param name="options">The options.</param>
    /// <param name="built">Built tracks, from a cache.</param>
    public static (ValueList<DocumentCommand> Commands, Id<Production> Production) Build(TemplateCatalog catalog, Project project, Id<Production>? into, string title, DraftOptions? options = null, Func<Track, BuiltTrack>? built = null)
    {
        options ??= new DraftOptions();
        var commands = new List<DocumentCommand>();
        var document = project;
        Production book;
        if (into is { } id && project.Productions.FirstOrDefault(p => p.Id == id) is { } existing)
        {
            book = existing;
        }
        else
        {
            var preset = catalog.For(project.Templates).Preset(options.Preset);
            book = new Production
            {
                Id = Id<Production>.New(),
                Kind = ProductionKind.PhotoBook,
                Title = title,
                Preset = options.Preset,
                Unit = preset?.Unit ?? PageUnit.Millimetres,
                PageSize = preset?.PageSize ?? new Size(297, 210),
                BleedMm = preset?.BleedMm ?? 3,
            };
            var add = new AddProduction(book);
            commands.Add(add);
            document = add.Apply(document).Document;
        }

        var lib = document.Library.ToDictionary(m => m.Id);
        IReadOnlyList<MediaItem> Items(IEnumerable<Id<MediaItem>> ids) => [.. ids.Where(lib.ContainsKey).Select(i => lib[i])];
        var groups = document.Storyboard.Chapters.Select(c => (Chapter: (Chapter?)c, Media: Items(c.Media.Value))).Where(g => g.Media.Count > 0).ToList();
        var unsorted = ChapterPhotos.Unsorted(document);
        if (unsorted.Count > 0 && (groups.Count == 0 || document.Storyboard.Chapters.All(c => c.Span.Value.Days.Count == 0)))
        {
            groups.Add((null, unsorted));
        }

        // The plan: the role of each page and the photos it gets.
        var plan = new List<(string Key, string Template, Chapter? Chapter, IReadOnlyList<MediaItem> Photos)>();
        var all = groups.SelectMany(g => g.Media).ToList();
        if (all.Count > 0) plan.Add(("cover", "jourfin.pages.cover", null, [all.MaxBy(m => m.Rating) is { Rating: > 0 } rated ? rated : all[0]]));
        foreach (var (chapter, media) in groups)
        {
            var key = chapter?.Id.Value.ToString("D") ?? "unsorted";
            var rest = media;
            if (chapter is not null)
            {
                plan.Add(("opener/" + key, "jourfin.pages.chapter-opener", chapter, [media[0]]));
                rest = [.. media.Skip(1)];
            }
            var per = Math.Clamp(options.PhotosPerPage, 1, 4);
            var chunks = rest.Chunk(per).Select(c => (IReadOnlyList<MediaItem>)c).ToList();
            // A last page with one photo joins the one before while that stays at four or fewer.
            if (chunks.Count > 1 && chunks[^1].Count == 1 && chunks[^2].Count < 4)
            {
                chunks[^2] = [.. chunks[^2], .. chunks[^1]];
                chunks.RemoveAt(chunks.Count - 1);
            }
            for (var i = 0; i < chunks.Count; i++) plan.Add(($"photos/{key}/{i}", "jourfin.pages.photos", chapter, chunks[i]));
        }
        if (document.TripSnapshots.Count > 0 || document.Tracks.Count > 0) plan.Add(("summary", "jourfin.pages.trip-summary", null, all.Take(4).ToList()));

        var current = book.Pages.ToDictionary(p => p.Id);
        var desired = new List<(Page Page, string Template, IReadOnlyList<MediaItem> Photos, bool Keep)>();
        foreach (var (key, template, chapter, photos) in plan)
        {
            var pageId = new Id<Page>(Derived(book.Id.Value, key));
            desired.Add(current.TryGetValue(pageId, out var old) && old.Edited
                ? (old, template, photos, true)
                : (new Page { Id = pageId, Chapter = chapter?.Id, Template = template }, template, photos, false));
        }

        // Draft pages no longer in the plan go unless someone edited them; everything else stays where it was.
        var possible = desired.Select(d => d.Page.Id).ToHashSet();
        var keys = DraftKeys(book.Id.Value, document);
        var final = desired.Select(d => d.Page).ToList();
        foreach (var page in book.Pages.Where(p => !possible.Contains(p.Id) && (p.Template is null || !keys.Contains(p.Id.Value) || p.Edited)))
        {
            // After the page it followed, or at the start.
            var index = book.Pages.ToList().IndexOf(page);
            var after = book.Pages.Take(index).Reverse().FirstOrDefault(p => final.Any(f => f.Id == p.Id));
            final.Insert(after is null ? 0 : final.FindIndex(f => f.Id == after.Id) + 1, page);
        }

        // Now that every page has its place (left or right of a spread), the draft pages are filled.
        var placed = book with { Pages = final.ToValueList() };
        var context = document with { Productions = document.Productions.Replace(p => p.Id == book.Id, _ => placed) };
        foreach (var (page, template, photos, keep) in desired.Where(d => !d.Keep))
        {
            var made = PageLayouts.Build(catalog, context, placed, page, template, photos, built);
            var index = final.FindIndex(f => f.Id == page.Id);
            if (made is null) final.RemoveAt(index);
            else final[index] = made.Page with { Chapter = page.Chapter, Template = template };
        }
        if (!final.Select(p => p.Id).SequenceEqual(book.Pages.Select(p => p.Id)) || final.Zip(book.Pages).Any(x => x.First != x.Second))
        {
            commands.Add(new SetProductionPages(book.Id, final.ToValueList()));
        }
        return (commands.ToValueList(), book.Id);
    }

    /// <summary>Every page id a draft of this book could have made for the current chapters.</summary>
    private static HashSet<Guid> DraftKeys(Guid book, Project project)
    {
        var keys = new HashSet<Guid> { Derived(book, "cover"), Derived(book, "summary") };
        foreach (var key in project.Storyboard.Chapters.Select(c => c.Id.Value.ToString("D")).Append("unsorted"))
        {
            keys.Add(Derived(book, "opener/" + key));
            for (var i = 0; i < 200; i++) keys.Add(Derived(book, $"photos/{key}/{i}"));
        }
        return keys;
    }

    private static Guid Derived(Guid book, string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(book.ToString("D") + "/draft/" + key));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}
