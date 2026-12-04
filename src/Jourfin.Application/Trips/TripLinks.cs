using Jourfin.Application.Projects;
using Jourfin.Application.Recordings;
using Jourfin.Geo.Recordings;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Application.Trips;

/// <summary>What changed in a trip between two snapshots, for the "Updated from trip" notice.</summary>
/// <param name="Days">Days added or removed.</param>
/// <param name="Items">Schedule items added or removed.</param>
/// <param name="Times">Items whose time changed.</param>
/// <param name="Titles">Items, places, people or the trip whose names changed.</param>
/// <param name="Places">Places that moved, were added or were removed.</param>
/// <param name="Files">Attachments added or removed.</param>
public sealed record TripChanges(int Days, int Items, int Times, int Titles, int Places, int Files)
{
    /// <summary>No change.</summary>
    public static TripChanges None { get; } = new(0, 0, 0, 0, 0, 0);

    /// <summary>Whether anything changed.</summary>
    public bool Any => this != None;

    /// <summary>Compares two snapshots of the same trip.</summary>
    /// <param name="before">The old snapshot, or null when there was none.</param>
    /// <param name="after">The new snapshot.</param>
    public static TripChanges Between(TripSnapshot? before, TripSnapshot after)
    {
        if (before is null) return new(after.Days.Count, after.Items.Count(), 0, 0, after.Places.Count, after.Items.Sum(i => i.Files.Count));
        static int Diff<T, TKey>(IEnumerable<T> a, IEnumerable<T> b, Func<T, TKey> key) => a.Select(key).ToHashSet().OnlyInOne(b.Select(key));
        var old = before.Items.ToDictionary(i => i.Id);
        var now = after.Items.ToDictionary(i => i.Id);
        var both = old.Keys.Intersect(now.Keys).ToList();
        var oldPlaces = before.Places.ToDictionary(p => p.Id);
        var places = Diff(before.Places, after.Places, p => p.Id)
            + after.Places.Count(p => oldPlaces.TryGetValue(p.Id, out var o) && (o.Latitude, o.Longitude) != (p.Latitude, p.Longitude));
        var titles = both.Count(id => old[id].Title != now[id].Title)
            + after.Places.Count(p => oldPlaces.TryGetValue(p.Id, out var o) && o.Name != p.Name)
            + after.People.Count(p => before.People.FirstOrDefault(o => o.Id == p.Id) is { } o && o.Name != p.Name)
            + (before.Title == after.Title ? 0 : 1);
        return new TripChanges(
            Diff(before.Days, after.Days, d => d.Date),
            Diff(old.Values, now.Values, i => i.Id),
            both.Count(id => (old[id].Start, old[id].End, old[id].Precision) != (now[id].Start, now[id].End, now[id].Precision)),
            titles,
            places,
            Diff(old.Values.SelectMany(i => i.Files), now.Values.SelectMany(i => i.Files), f => f.Hash));
    }
}

/// <summary>The result of linking or updating a trip.</summary>
/// <param name="Link">The link as it is now.</param>
/// <param name="Changes">What changed in the trip.</param>
/// <param name="Applied">Whether a command was applied (false when nothing changed or the command was refused).</param>
/// <param name="Problems">Why it was refused, if it was.</param>
public sealed record TripUpdate(TripLink Link, TripChanges Changes, bool Applied, ValueList<Diagnostic> Problems);

/// <summary>
/// Links, updates and unlinks trips of an open project (T04). Each is one undoable command: the link, its snapshot
/// and the chapters per day together. Reading the trip is <see cref="TripReader"/>'s; nothing is written into it.
/// </summary>
/// <param name="workspace">The open project.</param>
/// <param name="clock">The clock for the time a snapshot was taken.</param>
/// <param name="reader">Reads trips; the real Git command line by default.</param>
public sealed class TripLinks(ProjectWorkspace workspace, IClock clock, TripReader? reader = null)
{
    private readonly TripReader _reader = reader ?? new TripReader();

    /// <summary>The reader in use.</summary>
    public TripReader Reader => _reader;

    /// <summary>Links the trip in a folder: the link, its snapshot at the current version, and one chapter per day.</summary>
    /// <param name="folder">The trip folder.</param>
    /// <param name="cancellation">Cancels the read.</param>
    public async Task<TripUpdate> LinkAsync(string folder, CancellationToken cancellation = default)
    {
        var full = Path.GetFullPath(folder);
        if (workspace.Document.Trips.FirstOrDefault(t => SamePath(t.Path, full)) is { } existing) return await UpdateAsync(existing.Id, cancellation: cancellation);
        var id = Id<TripLink>.New();
        var read = await _reader.ReadAsync(full, id, cancellation: cancellation, attachments: IsTrackFile);
        var link = new TripLink { Id = id, Path = full, Remote = read.Remote, Commit = read.Commit, Variant = read.Variant, Imported = clock.GetCurrentInstant(), Unsaved = read.Unsaved };
        var withLink = workspace.Document with { Trips = workspace.Document.Trips.Add(link) };
        var commands = new List<DocumentCommand> { new AddTripLink(link), new SetTripSnapshot(id, read.Snapshot) };
        commands.AddRange(TripChapters.Follow(withLink, read.Snapshot));
        commands.AddRange(new RecordingImport(workspace).FromTrip(withLink, id, read.Attachments));
        var result = workspace.Execute(new CommandGroup("Command.LinkTrip", TrackSuggestions.Then(workspace.Document, commands).ToValueList()));
        return new TripUpdate(link, TripChanges.Between(null, read.Snapshot), result.Succeeded, result.Diagnostics);
    }

    /// <summary>
    /// Takes a new snapshot of a linked trip ("Update from trip", or the follower when a version arrives). Nothing
    /// is applied when the trip did not change; otherwise one "Updated from trip" step that keeps every override.
    /// </summary>
    /// <param name="id">The link.</param>
    /// <param name="unsaved">Use changes not yet in a version ("Use them now").</param>
    /// <param name="cancellation">Cancels the read.</param>
    public async Task<TripUpdate> UpdateAsync(Id<TripLink> id, bool unsaved = false, CancellationToken cancellation = default)
    {
        var link = workspace.Document.Trips.FirstOrDefault(t => t.Id == id) ?? throw new ArgumentException("No such trip link.", nameof(id));
        var read = await _reader.ReadAsync(link.Path, id, unsaved, cancellation, IsTrackFile);
        // The document may have changed while the trip was read; work on what it is now.
        var document = workspace.Document;
        link = document.Trips.FirstOrDefault(t => t.Id == id) ?? link;
        var before = document.TripSnapshots.FirstOrDefault(s => s.Id == id);
        var updated = link with { Remote = read.Remote ?? link.Remote, Commit = read.Commit, Variant = read.Variant ?? link.Variant, Unsaved = read.Unsaved };
        var changes = TripChanges.Between(before, read.Snapshot);
        var commands = new List<DocumentCommand>();
        if (before != read.Snapshot) commands.Add(new SetTripSnapshot(id, read.Snapshot));
        if (updated with { Imported = null } != link with { Imported = null } || commands.Count > 0) commands.Insert(0, new UpdateTripLink(updated with { Imported = clock.GetCurrentInstant() }));
        commands.AddRange(TripChapters.Follow(document, read.Snapshot));
        commands.AddRange(new RecordingImport(workspace).FromTrip(document, id, read.Attachments));
        if (commands.Count == 0) return new TripUpdate(link, TripChanges.None, false, []);
        var result = workspace.Execute(new CommandGroup("Command.UpdatedFromTrip", TrackSuggestions.Then(document, commands).ToValueList()));
        return new TripUpdate(workspace.Document.Trips.FirstOrDefault(t => t.Id == id) ?? link, changes, result.Succeeded, result.Diagnostics);
    }

    /// <summary>
    /// Unlinks a trip: its snapshot goes, chapters nobody touched go, and chapters someone changed stay as trip-less
    /// chapters with their days. One undoable step.
    /// </summary>
    /// <param name="id">The link.</param>
    public CommandResult Unlink(Id<TripLink> id)
    {
        var document = workspace.Document;
        var commands = new List<DocumentCommand>();
        var chapters = document.Storyboard.Chapters.Where(c => c.Trip == id).ToList();
        var kept = chapters.Where(c => c.Title.IsOverridden || c.Span.IsOverridden || c.Media.IsOverridden || c.Media.Value.Count > 0 || c.Notes.Length > 0 || !c.Extensions.IsEmpty).ToList();
        commands.AddRange(chapters.Except(kept).Select(c => new RemoveChapter(c.Id)));
        if (kept.Count > 0) commands.Add(new RestoreChapters(kept.Select(c => c with { Trip = null }).ToValueList()));
        if (document.TripSnapshots.Any(s => s.Id == id)) commands.Add(new SetTripSnapshot(id, null));
        commands.Add(new RemoveTripLink(id));
        return workspace.Execute(new CommandGroup("Command.UnlinkTrip", commands.ToValueList()));
    }

    /// <summary>Changes how Jourfin follows a trip.</summary>
    /// <param name="id">The link.</param>
    /// <param name="follow">Versions, every change, or off.</param>
    public CommandResult SetFollow(Id<TripLink> id, TripFollow follow) =>
        workspace.Execute(new UpdateTripLink(workspace.Document.Trips.First(t => t.Id == id) with { Follow = follow }));

    /// <summary>Whether a trip attachment may be a recording: by its name or media type (TRACKS.md §2.4).</summary>
    /// <param name="file">The attachment.</param>
    public static bool IsTrackFile(TripFile file) =>
        RecordingReaders.Extensions.Any(e => file.Name.EndsWith("." + e, StringComparison.OrdinalIgnoreCase))
        || file.MediaType is "application/gpx+xml" or "application/vnd.ant.fit" or "application/vnd.garmin.tcx+xml" or "application/vnd.google-earth.kml+xml"
            or "application/vnd.google-earth.kmz" or "application/geo+json";

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), b.TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

internal static class SetCounts
{
    /// <summary>How many keys are in only one of the two sets.</summary>
    public static int OnlyInOne<T>(this HashSet<T> a, IEnumerable<T> b)
    {
        a.SymmetricExceptWith(b);
        return a.Count;
    }
}
