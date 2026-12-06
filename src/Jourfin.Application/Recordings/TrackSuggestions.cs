using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;

namespace Jourfin.Application.Recordings;

/// <summary>
/// The tracks Jourfin suggests from the recordings (TRACKS.md §§2.2, 2.4, 3.7): one per trip item with track files,
/// named after the item, with its kind; one per group of consecutive recordings to join; one per other recording.
/// Recordings kept only as a reference to a more precise duplicate are in none. Suggested tracks nobody edited follow
/// the recordings; edited ones stay as they are; deleted ones stay deleted.
/// </summary>
public static class TrackSuggestions
{
    /// <summary>
    /// The commands that make the suggested tracks follow a document; empty when they already do. New ids come from
    /// <paramref name="newId"/>.
    /// </summary>
    /// <param name="document">The project as it is, or as it will be after other commands.</param>
    /// <param name="newId">Makes ids for new tracks and parts.</param>
    public static ValueList<DocumentCommand> Follow(Project document, Func<Guid>? newId = null)
    {
        newId ??= Guid.CreateVersion7;
        var desired = Desired(document).ToList();
        var existing = document.Tracks.Where(t => t.Source is not null).GroupBy(t => t.Source!.Key).ToDictionary(g => g.Key, g => g.First());
        var commands = new List<DocumentCommand>();
        foreach (var (source, name, kind, recordings) in desired)
        {
            var key = source.Key;
            if (existing.TryGetValue(key, out var track))
            {
                if (track.Edited) continue;
                var ids = track.Parts.OfType<RecordingPart>().ToDictionary(p => p.Recording, p => p.Id);
                var parts = recordings.Select(r => (TrackPart)new RecordingPart { Id = ids.TryGetValue(r, out var id) ? id : newId(), Recording = r }).ToValueList();
                var updated = track with { Name = name, Kind = kind, Parts = parts };
                if (updated != track) commands.Add(new ReplaceTrack(updated));
                continue;
            }
            if (document.DeclinedTracks.Contains(key)) continue;
            commands.Add(new CreateTrack(new Track
            {
                Id = new Id<Track>(newId()),
                Name = name,
                Kind = kind,
                Source = source,
                Parts = recordings.Select(r => (TrackPart)new RecordingPart { Id = newId(), Recording = r }).ToValueList(),
            }));
        }
        var wanted = desired.Select(d => d.Source.Key).ToHashSet();
        // A suggested track a page shows stays, as if someone had edited it.
        foreach (var track in document.Tracks.Where(t => t.Source is not null && !t.Edited && !wanted.Contains(t.Source.Key) && TrackUse.PageShowing(document, t.Id) is null))
        {
            commands.Add(new RemoveSuggestedTrack(track.Id));
        }
        return commands.ToValueList();
    }

    /// <summary>A command together with what it changes in the suggested tracks, as one undoable step.</summary>
    /// <param name="document">The project before the command.</param>
    /// <param name="command">The command.</param>
    public static DocumentCommand With(Project document, DocumentCommand command)
    {
        if (command.Validate(document).Any(d => d.Severity == Severity.Error)) return command;
        var follow = Follow(command.Apply(document).Document);
        return follow.Count == 0 ? command : new CommandGroup(command.LabelKey, [command, .. follow]);
    }

    /// <summary>Commands followed by what they change in the suggested tracks.</summary>
    /// <param name="document">The project before them.</param>
    /// <param name="commands">The commands, in order.</param>
    public static IReadOnlyList<DocumentCommand> Then(Project document, IReadOnlyList<DocumentCommand> commands)
    {
        var after = document;
        foreach (var command in commands)
        {
            if (command.Validate(after).Any(d => d.Severity == Severity.Error)) return commands;
            after = command.Apply(after).Document;
        }
        return [.. commands, .. Follow(after)];
    }

    private static IEnumerable<(TrackSource Source, string Name, string Kind, List<Id<Recording>> Recordings)> Desired(Project document)
    {
        var usable = document.Recordings.Where(r => !r.ReferenceOnly.Value).OrderBy(r => r.Span?.From ?? NodaTime.Instant.MaxValue).ThenBy(r => r.Id.Value).ToList();
        var covered = new HashSet<Id<Recording>>();

        // One track per trip item with track files, named after the item.
        var byItem = usable.SelectMany(r => r.Origins.Where(o => o is { Kind: "trip", Trip: not null, Item: not null }).Select(o => (Key: (o.Trip!.Value, o.Item!.Value), Recording: r)))
            .GroupBy(x => x.Key).OrderBy(g => g.Min(x => x.Recording.Span?.From ?? NodaTime.Instant.MaxValue)).ThenBy(g => g.Key.Item2);
        foreach (var group in byItem)
        {
            var (trip, item) = group.Key;
            var snapshot = document.TripSnapshots.FirstOrDefault(s => s.Id == trip);
            var tripItem = snapshot?.Items.FirstOrDefault(i => i.Id == item);
            var recordings = group.Select(x => x.Recording).DistinctBy(r => r.Id).ToList();
            foreach (var r in recordings) covered.Add(r.Id);
            yield return (new TrackSource("trip", trip, item), tripItem?.Title ?? recordings[0].Name, KindOf(snapshot, tripItem), [.. recordings.Select(r => r.Id)]);
        }

        // One track per group of consecutive recordings someone did not keep separate.
        foreach (var group in usable.Where(r => !covered.Contains(r.Id) && r.JoinGroup.Value is not null).GroupBy(r => r.JoinGroup.Value!.Value))
        {
            var recordings = group.ToList();
            foreach (var r in recordings) covered.Add(r.Id);
            yield return (new TrackSource("join", Group: group.Key), recordings[0].Name, "walk", [.. recordings.Select(r => r.Id)]);
        }

        // One track for every other recording.
        foreach (var r in usable.Where(r => !covered.Contains(r.Id)))
        {
            yield return (new TrackSource("recording", Recording: r.Id), r.Name, "walk", [r.Id]);
        }
    }

    /// <summary>A track's kind from its trip item: the transport type for journeys, a walk otherwise.</summary>
    private static string KindOf(TripSnapshot? snapshot, TripItem? item)
    {
        if (item is null) return "walk";
        if (snapshot?.Legs.FirstOrDefault(l => l.Id == item.Id) is { } leg) return leg.Kind switch
        {
            "flight" or "train" or "ferry" or "bus" or "car" or "bike" => leg.Kind,
            "bicycle" => "bike",
            "ship" => "ferry",
            "taxi" or "rideshare" => "car",
            "walking" => "walk",
            _ => "other",
        };
        return item.Category is "hiking" ? "hike" : "walk";
    }
}

/// <summary>Changes to recordings that keep the suggested tracks in step, each as one undoable step.</summary>
public static class RecordingEdits
{
    /// <summary>
    /// Removes a recording: the suggested tracks nobody edited let go of it first, and follow afterwards. Null when a
    /// track someone made or edited uses it; then the person decides about that track first.
    /// </summary>
    /// <param name="document">The project.</param>
    /// <param name="id">The recording.</param>
    public static DocumentCommand? Remove(Project document, Id<Recording> id)
    {
        var users = document.Tracks.Where(t => t.Recordings.Contains(id)).ToList();
        if (users.Any(t => t.Source is null || t.Edited || TrackUse.PageShowing(document, t.Id) is not null)) return null;
        var commands = new List<DocumentCommand>();
        foreach (var track in users)
        {
            var parts = track.Parts.Where(p => p is not RecordingPart r || r.Recording != id).ToValueList();
            commands.Add(parts.Count == 0 ? new RemoveSuggestedTrack(track.Id) : new ReplaceTrack(track with { Parts = parts }));
        }
        commands.Add(new RemoveRecording(id));
        var all = TrackSuggestions.Then(document, commands);
        return new CommandGroup("Command.RemoveRecording", all.ToValueList());
    }
}
