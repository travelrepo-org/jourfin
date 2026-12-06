using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>Adds a track: one made by hand, or one Jourfin suggests.</summary>
/// <param name="Track">The track.</param>
/// <param name="Before">The track to put it before; null for the end.</param>
public sealed record CreateTrack(Track Track, Id<Track>? Before = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.CreateTrack";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Track.Id.Value) is { Count: > 0 } taken ? taken
        : TrackEdits.CheckRecordings(document, Track) is { Count: > 0 } missing ? missing
        : Positions.CheckAdd(document.Tracks, Track, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with { Tracks = Positions.Insert(document.Tracks, Track, Before?.Value) }, new RemoveSuggestedTrack(Track.Id), Track.Id.Value);
}

/// <summary>
/// Deletes a track. A track Jourfin suggested stays deleted: its source goes on the list of declined suggestions, so
/// updates and imports do not bring it back (TRACKS.md §2.4). The recordings stay.
/// </summary>
/// <param name="Id">The track.</param>
public sealed record RemoveTrack(Id<Track> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveTrack";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Tracks, Id.Value) ? Invalid(DiagnosticCodes.NotFound, Id.Value)
        : TrackUse.PageShowing(document, Id) is { } page ? Invalid(DiagnosticCodes.TrackInUse, Id.Value, document.Tracks.First(t => t.Id == Id).Name, page)
        : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (tracks, removed, next) = Positions.Remove(document.Tracks, Id.Value);
        var key = removed.Source?.Key;
        var declined = key is null || document.DeclinedTracks.Contains(key) ? document.DeclinedTracks : document.DeclinedTracks.Add(key);
        return Done(document with { Tracks = tracks, DeclinedTracks = declined },
            new RestoreTrack(removed, next is { } n ? new Id<Track>(n) : null, declined != document.DeclinedTracks ? key : null), Id.Value);
    }
}

/// <summary>Puts a deleted track back where it was, and its suggestion off the declined list: the undo of <see cref="RemoveTrack"/>.</summary>
/// <param name="Track">The track.</param>
/// <param name="Before">The track it stood before.</param>
/// <param name="Undecline">The declined key to take back, if deleting added one.</param>
public sealed record RestoreTrack(Track Track, Id<Track>? Before, string? Undecline) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.RemoveTrack";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        ProjectIds.CheckNew(document, Track.Id.Value) is { Count: > 0 } taken ? taken : Positions.CheckAdd(document.Tracks, Track, Before?.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document) =>
        Done(document with
        {
            Tracks = Positions.Insert(document.Tracks, Track, Before?.Value),
            DeclinedTracks = Undecline is null ? document.DeclinedTracks : document.DeclinedTracks.Where(k => k != Undecline).ToValueList(),
        }, new RemoveTrack(Track.Id), Track.Id.Value);
}

/// <summary>Takes away a suggested track nobody edited, as a rebuild of the suggestions does; not declined, unlike <see cref="RemoveTrack"/>.</summary>
/// <param name="Id">The track.</param>
public sealed record RemoveSuggestedTrack(Id<Track> Id) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateTracks";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.Has(document.Tracks, Id.Value) ? Valid : Invalid(DiagnosticCodes.NotFound, Id.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var (tracks, removed, next) = Positions.Remove(document.Tracks, Id.Value);
        return Done(document with { Tracks = tracks }, new CreateTrack(removed, next is { } n ? new Id<Track>(n) : null), Id.Value);
    }
}

/// <summary>
/// Sets a whole track as it is to be: the undo of every edit, and how a rebuild of the suggestions follows the
/// recordings and the trip. It does not mark the track as edited.
/// </summary>
/// <param name="Track">The track as it is to be.</param>
public sealed record ReplaceTrack(Track Track) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateTracks";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Tracks, Track.Id.Value) ? Invalid(DiagnosticCodes.NotFound, Track.Id.Value) : TrackEdits.CheckRecordings(document, Track);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var old = document.Tracks.First(t => t.Id == Track.Id);
        return Done(document with { Tracks = document.Tracks.Replace(t => t.Id == Track.Id, _ => Track) }, new ReplaceTrack(old), Track.Id.Value);
    }
}

/// <summary>
/// The base of the commands that change one track's recipe (TRACKS.md §8). A track Jourfin suggested becomes edited,
/// so later updates leave it as it is. The inverse puts the whole track back.
/// </summary>
/// <param name="Track">The track.</param>
public abstract record TrackEdit(Id<Track> Track) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.EditTrack";

    /// <inheritdoc />
    public sealed override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Tracks.FirstOrDefault(t => t.Id == Track) is not { } track) return Invalid(DiagnosticCodes.NotFound, Track.Value);
        if (Check(track, document) is { Count: > 0 } problems) return problems;
        return TrackEdits.CheckRecordings(document, Change(track, document));
    }

    /// <inheritdoc />
    public sealed override Applied Apply(Project document)
    {
        var old = document.Tracks.First(t => t.Id == Track);
        var changed = Change(old, document) with { Edited = old.Edited || old.Source is not null };
        return Done(document with { Tracks = document.Tracks.Replace(t => t.Id == Track, _ => changed) }, new ReplaceTrack(old), Track.Value);
    }

    /// <summary>What stops the edit, beyond the track being there.</summary>
    protected virtual ValueList<Diagnostic> Check(Track track, Project document) => Valid;

    /// <summary>The track after the edit.</summary>
    protected abstract Track Change(Track track, Project document);

    /// <summary>A problem when the part is missing or of another kind.</summary>
    protected static ValueList<Diagnostic> Part<T>(Track track, Guid part, string kind) where T : TrackPart =>
        track.Parts.FirstOrDefault(p => p.Id == part) is not { } found ? Invalid(DiagnosticCodes.NotFound, part)
        : found is T ? Valid : Invalid(DiagnosticCodes.PartKind, part, kind);

    /// <summary>The track with one part changed.</summary>
    protected static Track With<T>(Track track, Guid part, Func<T, TrackPart> change) where T : TrackPart =>
        track with { Parts = track.Parts.Replace(p => p.Id == part, p => change((T)p)) };
}

/// <summary>Renames a track.</summary>
public sealed record RenameTrack(Id<Track> Track, string Name) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => string.IsNullOrWhiteSpace(Name) ? Invalid(DiagnosticCodes.EmptyName, Track.Value) : Valid;

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Name = Name.Trim() };
}

/// <summary>Sets what kind of journey a track is: hike, walk, run, bike, car, bus, train, ferry, flight or other.</summary>
public sealed record SetTrackKind(Id<Track> Track, string Kind) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Kind = Kind };
}

/// <summary>Puts a track in a chapter by hand, or back to "by time" (null).</summary>
public sealed record SetTrackChapter(Id<Track> Track, Id<Chapter>? Chapter) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) =>
        Chapter is { } c && !Positions.Has(document.Storyboard.Chapters, c.Value) ? Invalid(DiagnosticCodes.NotFound, c.Value) : Valid;

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Chapter = Chapter };
}

/// <summary>Adds a part, such as a dropped recording, a drawn line or a leg.</summary>
public sealed record AddPart(Id<Track> Track, TrackPart Part, Guid? Before = null) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) =>
        track.Parts.Any(p => p.Id == Part.Id) || ProjectIds.CheckNew(document, Part.Id).Count > 0 ? Invalid(DiagnosticCodes.DuplicateId, Part.Id)
        : Before is { } b && track.Parts.All(p => p.Id != b) ? Invalid(DiagnosticCodes.PositionNotFound, b) : Valid;

    /// <inheritdoc />
    protected override Track Change(Track track, Project document)
    {
        var at = Before is { } b ? track.Parts.IndexOf(p => p.Id == b) : track.Parts.Count;
        return track with { Parts = track.Parts.Take(at).Append(Part).Concat(track.Parts.Skip(at)).ToValueList() };
    }
}

/// <summary>Removes a part. The recording it used stays.</summary>
public sealed record RemovePart(Id<Track> Track, Guid Part) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<TrackPart>(track, Part, "part");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Parts = track.Parts.Where(p => p.Id != Part).ToValueList() };
}

/// <summary>Moves a part before another, or to the end (null).</summary>
public sealed record MovePart(Id<Track> Track, Guid Part, Guid? Before) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) =>
        Part<TrackPart>(track, Part, "part") is { Count: > 0 } p ? p : Before is { } b && (b == Part || track.Parts.All(x => x.Id != b)) ? Invalid(DiagnosticCodes.PositionNotFound, b) : Valid;

    /// <inheritdoc />
    protected override Track Change(Track track, Project document)
    {
        var part = track.Parts.First(p => p.Id == Part);
        var rest = track.Parts.Where(p => p.Id != Part).ToList();
        var at = Before is { } b ? rest.FindIndex(p => p.Id == b) : rest.Count;
        rest.Insert(at, part);
        return track with { Parts = rest.ToValueList() };
    }
}

/// <summary>Sets the range kept of a recording part: trims its start and end; null keeps all of it.</summary>
public sealed record SetPartRange(Id<Track> Track, Guid Part, TimeRange? Keep) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<RecordingPart>(track, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<RecordingPart>(track, Part, p => p with { Keep = Keep });
}

/// <summary>Cuts a range out of a recording part, such as a lunch break or a bus ride.</summary>
public sealed record CutRange(Id<Track> Track, Guid Part, TimeRange Range) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<RecordingPart>(track, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) =>
        With<RecordingPart>(track, Part, p => p with { Cuts = p.Cuts.Append(Range).OrderBy(c => c.From).ToValueList() });
}

/// <summary>Puts back what cuts took out of a range.</summary>
public sealed record RestoreRange(Id<Track> Track, Guid Part, TimeRange Range) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<RecordingPart>(track, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<RecordingPart>(track, Part, p => p with
    {
        Cuts = p.Cuts.SelectMany(c => c.To <= Range.From || c.From >= Range.To ? [c]
            : new[] { new TimeRange(c.From, Range.From), new TimeRange(Range.To, c.To) }.Where(x => x.To > x.From)).ToValueList(),
    });
}

/// <summary>Moves one point of a recording part, addressed by its time or, without time, its distance along the recording.</summary>
public sealed record MovePoint(Id<Track> Track, Guid Part, Instant? Time, double? AtMetres, GeoPosition To) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<RecordingPart>(track, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<RecordingPart>(track, Part, p => p with
    {
        Edits = p.Edits.Where(e => e.Time != Time || e.AtMetres != AtMetres).Append(new PointEdit(Time, AtMetres, To)).ToValueList(),
    });
}

/// <summary>Removes one point of a recording part, addressed by its time or its distance.</summary>
public sealed record RemovePoint(Id<Track> Track, Guid Part, Instant? Time, double? AtMetres) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<RecordingPart>(track, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<RecordingPart>(track, Part, p => p with
    {
        Edits = p.Edits.Where(e => e.Time != Time || e.AtMetres != AtMetres).Append(new PointEdit(Time, AtMetres, null, Remove: true)).ToValueList(),
    });
}

/// <summary>Sets the points of a drawn part.</summary>
public sealed record SetWaypoints(Id<Track> Track, Guid Part, ValueList<Waypoint> Waypoints) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) =>
        Part<DrawnPart>(track, Part, "drawn") is { Count: > 0 } p ? p
        : Waypoints.FirstOrDefault(w => w.Media is { } m && !Positions.Has(document.Library, m.Value))?.Media is { } missing ? Invalid(DiagnosticCodes.NotFound, missing.Value) : Valid;

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<DrawnPart>(track, Part, p => p with { Waypoints = Waypoints });
}

/// <summary>Sets a leg's ends, shape and times.</summary>
public sealed record SetLeg(Id<Track> Track, Guid Part, LegEnd From, LegEnd To, LegShape Shape, Instant? Start, Instant? End) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<LegPart>(track, Part, "leg");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => With<LegPart>(track, Part, p => p with { From = From, To = To, Shape = Shape, Start = Start, End = End });
}

/// <summary>Turns a recording part around, for a route recorded the other way; or swaps a leg's ends.</summary>
public sealed record ReversePart(Id<Track> Track, Guid Part) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) =>
        track.Parts.FirstOrDefault(p => p.Id == Part) is null ? Invalid(DiagnosticCodes.NotFound, Part)
        : track.Parts.First(p => p.Id == Part) is RecordingPart or LegPart or DrawnPart ? Valid : Invalid(DiagnosticCodes.PartKind, Part, "recording");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with
    {
        Parts = track.Parts.Replace(p => p.Id == Part, p => p switch
        {
            RecordingPart r => r with { Reversed = !r.Reversed },
            LegPart l => l with { From = l.To, To = l.From, Start = l.End is null ? null : l.Start, End = l.Start is null ? null : l.End },
            DrawnPart d => d with { Waypoints = d.Waypoints.Reverse().ToValueList() },
            _ => p,
        }),
    };
}

/// <summary>Sets how a part connects to the one before it.</summary>
public sealed record SetJoin(Id<Track> Track, Guid Part, TrackJoin Join) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<TrackPart>(track, Part, "part");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Parts = track.Parts.Replace(p => p.Id == Part, p => p with { Join = Join }) };
}

/// <summary>Puts the parts in time order; parts without time keep their place after the timed ones.</summary>
public sealed record SortPartsByTime(Id<Track> Track) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override Track Change(Track track, Project document) =>
        track with { Parts = track.Parts.Select((p, i) => (p, i)).OrderBy(x => TrackEdits.StartOf(x.p, document) ?? Instant.MaxValue).ThenBy(x => x.i).Select(x => x.p).ToValueList() };
}

/// <summary>Sets a track's filters, such as smoothing or the pause threshold; pause decisions come along as given.</summary>
public sealed record SetFilter(Id<Track> Track, TrackFilters Filters) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override Track Change(Track track, Project document) => track with { Filters = Filters };
}

/// <summary>Decides one pause, addressed by a time within it: keep, collapse or trim; null takes the decision back.</summary>
public sealed record DecidePause(Id<Track> Track, Instant At, PauseAction? Action) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override Track Change(Track track, Project document)
    {
        var decisions = track.Filters.Decisions.Where(d => d.At != At);
        return track with { Filters = track.Filters with { Decisions = (Action is { } a ? decisions.Append(new PauseDecision(At, a)) : decisions).OrderBy(d => d.At).ToValueList() } };
    }
}

/// <summary>Sets a known height correction for a part, such as the height of the falls' viewing platform; null removes it.</summary>
public sealed record SetElevationOffset(Id<Track> Track, Guid Part, double? Metres) : TrackEdit(Track)
{
    /// <inheritdoc />
    protected override ValueList<Diagnostic> Check(Track track, Project document) => Part<TrackPart>(track, Part, "part");

    /// <inheritdoc />
    protected override Track Change(Track track, Project document)
    {
        var offsets = track.Filters.Offsets.Where(o => o.Part != Part);
        return track with { Filters = track.Filters with { Offsets = (Metres is { } m ? offsets.Append(new ElevationOffset(Part, m)) : offsets).ToValueList() } };
    }
}

/// <summary>
/// Splits a track at a time into two: what lies before stays, what lies after becomes a new track. A recording part
/// across the time becomes two parts, one in each track.
/// </summary>
/// <param name="Track">The track.</param>
/// <param name="At">The time.</param>
/// <param name="NewTrack">The id of the new track.</param>
/// <param name="NewPart">The id of the second half of a part the time falls in.</param>
public sealed record SplitTrack(Id<Track> Track, Instant At, Id<Track> NewTrack, Guid NewPart) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SplitTrack";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Tracks.FirstOrDefault(t => t.Id == Track) is not { } track) return Invalid(DiagnosticCodes.NotFound, Track.Value);
        if (ProjectIds.CheckNew(document, NewTrack.Value) is { Count: > 0 } taken) return taken;
        var (before, after) = Halves(track, document);
        return before.Count == 0 || after.Count == 0 ? Invalid(DiagnosticCodes.NothingToSplit, Track.Value) : Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var track = document.Tracks.First(t => t.Id == Track);
        var (before, after) = Halves(track, document);
        var first = track with { Parts = before.ToValueList(), Edited = track.Edited || track.Source is not null };
        var second = track with { Id = NewTrack, Parts = after.Select((p, i) => i == 0 ? p with { Join = TrackJoin.Direct } : p).ToValueList(), Source = null, Edited = false };
        var tracks = document.Tracks.Replace(t => t.Id == Track, _ => first);
        var at = tracks.IndexOf(t => t.Id == Track) + 1;
        var next = at < tracks.Count ? tracks[at].Id : (Id<Track>?)null;
        tracks = Positions.Insert(tracks, second, next?.Value);
        return Done(document with { Tracks = tracks }, new CommandGroup(LabelKey, [new RemoveSuggestedTrack(NewTrack), new ReplaceTrack(track)]), Track.Value, NewTrack.Value);
    }

    private (List<TrackPart> Before, List<TrackPart> After) Halves(Track track, Project document)
    {
        var before = new List<TrackPart>();
        var after = new List<TrackPart>();
        foreach (var part in track.Parts)
        {
            var span = TrackEdits.SpanOf(part, document);
            if (span is null || span.To <= At) before.Add(part);
            else if (span.From >= At) after.Add(part);
            else if (part is RecordingPart r)
            {
                before.Add(r with { Keep = new TimeRange(span.From, At) });
                after.Add(r with { Id = NewPart, Keep = new TimeRange(At, span.To) });
            }
            else before.Add(part);
        }
        return (before, after);
    }
}

/// <summary>Joins a second track onto the end of the first; the second goes. Both tracks' recordings stay.</summary>
/// <param name="First">The track that stays.</param>
/// <param name="Second">The track whose parts are appended.</param>
public sealed record JoinTracks(Id<Track> First, Id<Track> Second) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.JoinTracks";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        !Positions.Has(document.Tracks, First.Value) ? Invalid(DiagnosticCodes.NotFound, First.Value)
        : !Positions.Has(document.Tracks, Second.Value) ? Invalid(DiagnosticCodes.NotFound, Second.Value)
        : First == Second ? Invalid(DiagnosticCodes.DuplicateId, First.Value)
        : TrackUse.PageShowing(document, Second) is { } page ? Invalid(DiagnosticCodes.TrackInUse, Second.Value, document.Tracks.First(t => t.Id == Second).Name, page)
        : Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var first = document.Tracks.First(t => t.Id == First);
        var (tracks, second, next) = Positions.Remove(document.Tracks, Second.Value);
        var joined = first with { Parts = first.Parts.Concat(second.Parts).ToValueList(), Edited = first.Edited || first.Source is not null };
        tracks = tracks.Replace(t => t.Id == First, _ => joined);
        var key = second.Source?.Key;
        var declined = key is null || document.DeclinedTracks.Contains(key) ? document.DeclinedTracks : document.DeclinedTracks.Add(key);
        return Done(document with { Tracks = tracks, DeclinedTracks = declined },
            new CommandGroup(LabelKey, [new RestoreTrack(second, next is { } n ? new Id<Track>(n) : null, declined != document.DeclinedTracks ? key : null), new ReplaceTrack(first)]),
            First.Value, Second.Value);
    }
}

/// <summary>Helpers for track commands.</summary>
public static class TrackEdits
{
    /// <summary>A problem when a track names a recording the project does not have.</summary>
    internal static ValueList<Diagnostic> CheckRecordings(Project document, Track track) =>
        track.Recordings.FirstOrDefault(r => !Positions.Has(document.Recordings, r.Value)) is { IsEmpty: false } missing
            ? [DiagnosticCodes.Error(DiagnosticCodes.NotFound, missing.Value)]
            : [];

    /// <summary>When a part starts, if it has time.</summary>
    public static Instant? StartOf(TrackPart part, Project document) => SpanOf(part, document)?.From;

    /// <summary>The time a part spans, if it has time: a recording's kept range, a leg's times, a drawn part's timed points.</summary>
    public static TimeRange? SpanOf(TrackPart part, Project document)
    {
        switch (part)
        {
            case RecordingPart r when document.Recordings.FirstOrDefault(x => x.Id == r.Recording)?.Span is { } span:
                var from = r.Keep is { } k && k.From > span.From ? k.From : span.From;
                var to = r.Keep is { } k2 && k2.To < span.To ? k2.To : span.To;
                return to >= from ? new TimeRange(from, to) : null;
            case LegPart { Start: { } s, End: { } e }:
                return new TimeRange(s, e);
            case DrawnPart d when d.Waypoints.Where(w => w.Time is not null).Select(w => w.Time!.Value).ToList() is { Count: > 0 } times:
                return new TimeRange(times.Min(), times.Max());
            default:
                return null;
        }
    }
}

/// <summary>Where a track is shown on pages.</summary>
public static class TrackUse
{
    /// <summary>"Spring in Japan, page 4" for the first page whose map or elevation profile shows the track by its id, or null.</summary>
    /// <param name="project">The project.</param>
    /// <param name="track">The track.</param>
    public static string? PageShowing(Project project, Id<Track> track)
    {
        foreach (var production in project.Productions)
        {
            for (var i = 0; i < production.Pages.Count; i++)
            {
                if (production.Pages[i].Elements.Any(e => e is MapElement m && m.Tracks.Contains(track) || e is ElevationProfileElement p && p.Tracks.Contains(track)))
                {
                    return $"{production.Title}, {i + 1}";
                }
            }
        }
        return null;
    }
}
