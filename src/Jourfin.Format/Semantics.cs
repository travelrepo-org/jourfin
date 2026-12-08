using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Format.Container;

namespace Jourfin.Format;

/// <summary>
/// The checks a schema cannot make: references, unique ids, assets that must be in the file, durations of
/// timed pages. Separate from schema validation, as in TravelRepo.
/// </summary>
public static class Semantics
{
    /// <summary>Checks a project read from a file.</summary>
    /// <param name="project">The project.</param>
    /// <param name="assets">The hashes of the asset entries in the file.</param>
    /// <param name="documents">The documents as read, for what the model no longer shows (missing provenance).</param>
    public static ValueList<Diagnostic> Check(Project project, IReadOnlySet<ContentHash> assets, IReadOnlyDictionary<string, UnknownMapping>? documents = null)
    {
        var found = new List<Diagnostic>();
        void Error(string code, Guid? subject, params string[] args) => found.Add(Diagnostic.Error(code, subject, FormatCodes.Key(code), args));
        void Warning(string code, Guid? subject, params string[] args) => found.Add(Diagnostic.Warning(code, subject, FormatCodes.Key(code), args));

        var ids = new HashSet<Guid>();
        foreach (var id in AllIds(project))
        {
            if (!ids.Add(id)) Error(FormatCodes.DuplicateId, id, id.ToString());
        }

        var sources = project.Sources.Select(s => s.Id).ToHashSet();
        var library = project.Library.Select(m => m.Id).ToHashSet();
        var chapters = project.Storyboard.Chapters.Select(c => c.Id).ToHashSet();
        var trips = project.Trips.Select(t => t.Id).ToHashSet();
        var clocks = project.Clocks.Select(c => c.Id).ToHashSet();
        var themes = project.Themes.Select(t => t.Id).ToHashSet();
        void Ref(bool ok, Guid subject, string field, Guid target)
        {
            if (!ok) Error(FormatCodes.MissingReference, subject, field, target.ToString());
        }

        foreach (var item in project.Library)
        {
            Ref(sources.Contains(item.Source), item.Id.Value, "source", item.Source.Value);
            if (item.Taken?.Clock is { } clock) Ref(clocks.Contains(clock), item.Id.Value, "taken.clock", clock.Value);
            if (item.Stored == StoredForm.Original)
            {
                if (!assets.Contains(item.Hash)) Error(FormatCodes.AssetMissing, item.Id.Value, item.Name, item.Hash.Value);
                if (item.Motion is { } motion && !assets.Contains(motion.Hash)) Error(FormatCodes.AssetMissing, item.Id.Value, item.Name, motion.Hash.Value);
            }
        }
        foreach (var clock in project.Clocks)
        {
            if (clock.Anchor is { } anchor) Ref(library.Contains(anchor.Media), clock.Id.Value, "anchor.media", anchor.Media.Value);
        }
        foreach (var recording in project.Recordings)
        {
            if (recording.Original is { } original && !assets.Contains(original)) Error(FormatCodes.AssetMissing, recording.Id.Value, recording.Name, original.Value);
        }
        var recordings = project.Recordings.Select(r => r.Id).ToHashSet();
        var chapterIds = project.Storyboard.Chapters.Select(c => c.Id).ToHashSet();
        foreach (var track in project.Tracks)
        {
            foreach (var part in track.Parts.OfType<RecordingPart>()) Ref(recordings.Contains(part.Recording), track.Id.Value, "recording", part.Recording.Value);
            if (track.Chapter is { } chapter) Ref(chapterIds.Contains(chapter), track.Id.Value, "chapter", chapter.Value);
        }
        foreach (var font in project.Fonts)
        {
            if (!assets.Contains(font.File)) Error(FormatCodes.AssetMissing, font.Id.Value, $"{font.Family} {font.Style}", font.File.Value);
        }
        foreach (var chapter in project.Storyboard.Chapters)
        {
            foreach (var media in chapter.Media.Value.Concat(chapter.Candidates)) Ref(library.Contains(media), chapter.Id.Value, "media", media.Value);
            if (chapter.Trip is { } trip) Ref(trips.Contains(trip), chapter.Id.Value, "trip", trip.Value);
        }
        foreach (var production in project.Productions)
        {
            if (production.Theme is { } theme) Ref(themes.Contains(theme), production.Id.Value, "theme", theme.Value);
            foreach (var page in production.Pages)
            {
                if (page.Chapter is { } chapter) Ref(chapters.Contains(chapter), page.Id.Value, "chapter", chapter.Value);
                if (production.Kind.IsTimed && page.Duration is null) Warning(FormatCodes.NoDuration, page.Id.Value, production.Title);
                foreach (var map in page.Elements.OfType<MapElement>().Where(m => MapElement.EditorOnlyStyles.Contains(m.Style)))
                {
                    found.Add(DiagnosticCodes.Error(DiagnosticCodes.EditorOnlyStyle, map.Id.Value, map.Style));
                }
                foreach (var element in page.Elements)
                {
                    var tracks = element switch { MapElement m => m.Tracks, ElevationProfileElement e => e.Tracks, _ => [] };
                    foreach (var track in tracks) Ref(project.Tracks.Any(t => t.Id == track), element.Id.Value, "track", track.Value);
                }
                foreach (var element in page.Elements.OfType<MediaElement>())
                {
                    if (element.Media is { } media) Ref(library.Contains(media), element.Id.Value, "media", media.Value);
                    if (element is VideoElement video && video.Clip.To <= video.Clip.From) Error(FormatCodes.ClipRange, element.Id.Value, production.Title);
                }
            }
        }

        if (documents?.GetValueOrDefault(Layout.Media)?.Fields.FirstOrDefault(f => f.Key == "items")?.Value is UnknownSequence items)
        {
            foreach (var item in items.Items.OfType<UnknownMapping>())
            {
                if (item.Fields.FirstOrDefault(f => f.Key == "position")?.Value is UnknownMapping position && position.Fields.All(f => f.Key != "provenance"))
                {
                    var id = item.Fields.FirstOrDefault(f => f.Key == "id")?.Value is UnknownScalar { Value: { } text } && Guid.TryParse(text, out var g) ? g : (Guid?)null;
                    Warning(FormatCodes.NoProvenance, id, id?.ToString() ?? "");
                }
            }
        }
        return found.ToValueList();
    }

    private static IEnumerable<Guid> AllIds(Project p) =>
        new[] { p.Id.Value }
            .Concat(p.Trips.Select(e => e.Id.Value)).Concat(p.Sources.Select(e => e.Id.Value)).Concat(p.Library.Select(e => e.Id.Value))
            .Concat(p.Tracks.Select(e => e.Id.Value)).Concat(p.Clocks.Select(e => e.Id.Value)).Concat(p.Themes.Select(e => e.Id.Value))
            .Concat(p.Fonts.Select(e => e.Id.Value)).Concat(p.Storyboard.Chapters.Select(e => e.Id.Value))
            .Concat(p.Productions.SelectMany(x => x.Pages.SelectMany(page => page.Elements.Select(e => e.Id.Value).Prepend(page.Id.Value)).Prepend(x.Id.Value)));
}
