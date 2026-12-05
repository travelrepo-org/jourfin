using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Commands;

/// <summary>
/// Sets a camera's clock by hand (GEO.md §3.4): what to add to its wall time to get the local time in a zone, for all its
/// photos, also those whose files carry an offset. A null offset gives the camera back to calibration.
/// </summary>
/// <param name="Camera">The camera, as photos name it.</param>
/// <param name="Clock">The id of the manual clock.</param>
/// <param name="Offset">What to add to the wall time; null to remove the manual clock.</param>
/// <param name="Zone">The zone the corrected wall time belongs to.</param>
public sealed record SetCameraOffset(string Camera, Id<ClockOffset> Clock, Duration? Offset, string? Zone) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetCameraOffset";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (string.IsNullOrWhiteSpace(Camera)) return Invalid(DiagnosticCodes.EmptyName, Clock.Value);
        if (Zone is not null && DateTimeZoneProviders.Tzdb.GetZoneOrNull(Zone) is null) return Invalid(DiagnosticCodes.UnknownZone, Clock.Value, Zone);
        if (Offset is null && !document.Clocks.Any(c => c.Camera == Camera && c.Basis == ClockBasis.Manual)) return Invalid(DiagnosticCodes.NotFound, Clock.Value);
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var before = document.Clocks.Where(c => c.Camera == Camera).ToValueList();
        var others = document.Clocks.Where(c => c.Camera != Camera);
        var clocks = Offset is { } offset
            ? others.Append(new ClockOffset { Id = Clock, Camera = Camera, Offset = offset, Zone = Zone, Basis = ClockBasis.Manual }).ToValueList()
            // Back to calibration: the automatic clock comes back with the next fusion.
            : [.. others, .. before.Where(c => c.Basis != ClockBasis.Manual)];
        return Done(document with { Clocks = clocks }, new RestoreClocks(Camera, before), Clock.Value);
    }
}

/// <summary>
/// Says when a photo was taken, or during which schedule item (GEO.md §3.4). The photo's camera gets a manual clock
/// from its anchors: one gives the offset, two give the drift too. Neither time nor item removes the anchor.
/// </summary>
/// <param name="Media">The photo.</param>
/// <param name="Clock">The id the manual clock gets when the camera has none.</param>
/// <param name="At">When it was taken.</param>
/// <param name="Item">The schedule item it was taken during.</param>
public sealed record AnchorPhoto(Id<MediaItem> Media, Id<ClockOffset> Clock, Instant? At, Guid? Item = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.AnchorPhoto";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (document.Library.FirstOrDefault(m => m.Id == Media) is not { } item) return Invalid(DiagnosticCodes.NotFound, Media.Value);
        if (item.Camera is null || item.Taken?.Wall is null) return Invalid(DiagnosticCodes.NoCameraClock, Media.Value, item.Name);
        if (Item is { } id && !document.TripSnapshots.Any(t => t.Items.Any(i => i.Id == id && i.Start is not null))) return Invalid(DiagnosticCodes.NotFound, id);
        var manual = document.Clocks.FirstOrDefault(c => c.Camera == item.Camera && c.Basis == ClockBasis.Manual);
        if (At is null && Item is null && manual?.Anchors.Any(a => a.Media == Media) != true) return Invalid(DiagnosticCodes.NotFound, Media.Value);
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var camera = document.Library.First(m => m.Id == Media).Camera!;
        var before = document.Clocks.Where(c => c.Camera == camera).ToValueList();
        var manual = before.FirstOrDefault(c => c.Basis == ClockBasis.Manual);
        var anchors = (manual?.Anchors ?? []).Where(a => a.Media != Media).ToList();
        if (At is not null || Item is not null) anchors.Add(new PhotoAnchor(Media, At, Item));
        var others = document.Clocks.Where(c => c.Camera != camera);
        // A clock set by anchors takes its offset from them at the next fusion; until then it keeps the one it had.
        var clocks = anchors.Count == 0
            ? [.. others, .. before.Where(c => c.Basis != ClockBasis.Manual)]
            : others.Append((manual ?? new ClockOffset { Id = Clock, Camera = camera, Offset = before.FirstOrDefault()?.Offset ?? Duration.Zero, Zone = before.FirstOrDefault()?.Zone, Basis = ClockBasis.Manual })
                with
            { Anchors = anchors.ToValueList(), Basis = ClockBasis.Manual, Anchor = null, Residual = null }).ToValueList();
        return Done(document with { Clocks = clocks }, new RestoreClocks(camera, before), Media.Value);
    }
}

/// <summary>Puts a camera's clocks back as they were (the undo of <see cref="SetCameraOffset"/> and <see cref="AnchorPhoto"/>).</summary>
/// <param name="Camera">The camera.</param>
/// <param name="Clocks">Its clocks as they were.</param>
public sealed record RestoreClocks(string Camera, ValueList<ClockOffset> Clocks) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.SetCameraOffset";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) => Valid;

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var before = document.Clocks.Where(c => c.Camera == Camera).ToValueList();
        var clocks = document.Clocks.Where(c => c.Camera != Camera).Concat(Clocks).ToValueList();
        return Done(document with { Clocks = clocks }, new RestoreClocks(Camera, before), [.. Clocks.Concat(before).Select(c => c.Id.Value).Distinct()]);
    }
}

/// <summary>A media item's position, for putting it back.</summary>
/// <param name="Media">The item.</param>
/// <param name="Position">Its position, or none.</param>
public sealed record MediaPosition(Id<MediaItem> Media, TimelinePosition? Position);

/// <summary>
/// Places photos by hand (GEO.md §6): dragged onto the map or a place, one or a whole burst. The position is manual and
/// stays through every rebuild and trip update until it is cleared.
/// </summary>
/// <param name="Media">The photos.</param>
/// <param name="At">Where.</param>
/// <param name="Place">The trip place, when it was dropped on one.</param>
public sealed record PlaceMedia(ValueList<Id<MediaItem>> Media, GeoPosition At, Guid? Place = null) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.PlaceMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        if (Media.Count == 0) return Invalid(DiagnosticCodes.NotFound, null);
        if (Media.FirstOrDefault(id => !document.Library.Any(m => m.Id == id)) is { Value: var missing } && missing != Guid.Empty) return Invalid(DiagnosticCodes.NotFound, missing);
        if (Math.Abs(At.Latitude) > 90 || !double.IsFinite(At.Longitude)) return Invalid(DiagnosticCodes.OutOfRange, Media[0].Value);
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var ids = Media.ToHashSet();
        var before = document.Library.Where(m => ids.Contains(m.Id)).Select(m => new MediaPosition(m.Id, m.Position)).ToValueList();
        var longitude = (At.Longitude % 360 + 540) % 360 - 180;
        var library = document.Library.Select(m => ids.Contains(m.Id)
            ? m.WithPosition(new TimelinePosition(Math.Round(At.Latitude, 6), Math.Round(longitude, 6), m.Position?.Altitude, Provenance.Manual, 0, Place))
            : m).ToValueList();
        return Done(document with { Library = library }, new RestorePositions(before), [.. Media.Select(m => m.Value)]);
    }
}

/// <summary>
/// Takes away positions set by hand: each photo goes back to its own fix, or to none, and fusion places it
/// from the path again.
/// </summary>
/// <param name="Media">The photos.</param>
public sealed record ClearPlacement(ValueList<Id<MediaItem>> Media) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.ClearPlacement";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Media.Count > 0 && Media.All(id => document.Library.Any(m => m.Id == id && m.Position is { Provenance: Provenance.Manual }))
            ? Valid
            : Invalid(DiagnosticCodes.NotFound, Media.FirstOrDefault().Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var ids = Media.ToHashSet();
        var before = document.Library.Where(m => ids.Contains(m.Id)).Select(m => new MediaPosition(m.Id, m.Position)).ToValueList();
        var library = document.Library.Select(m => ids.Contains(m.Id) ? m.WithPosition(m.Gps) : m).ToValueList();
        return Done(document with { Library = library }, new RestorePositions(before), [.. Media.Select(m => m.Value)]);
    }
}

/// <summary>Puts positions back as they were (the undo of <see cref="PlaceMedia"/> and <see cref="ClearPlacement"/>).</summary>
/// <param name="Positions">The positions.</param>
public sealed record RestorePositions(ValueList<MediaPosition> Positions) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.PlaceMedia";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document) =>
        Positions.All(p => document.Library.Any(m => m.Id == p.Media)) ? Valid : Invalid(DiagnosticCodes.NotFound, Positions.FirstOrDefault()?.Media.Value);

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var map = Positions.ToDictionary(p => p.Media, p => p.Position);
        var before = document.Library.Where(m => map.ContainsKey(m.Id)).Select(m => new MediaPosition(m.Id, m.Position)).ToValueList();
        var library = document.Library.Select(m => map.TryGetValue(m.Id, out var position) ? m.WithPosition(position) : m).ToValueList();
        return Done(document with { Library = library }, new RestorePositions(before), [.. Positions.Select(p => p.Media.Value)]);
    }
}

/// <summary>What fusion derives for one media item: its corrected time and its position.</summary>
/// <param name="Media">The item.</param>
/// <param name="Taken">The capture time with the clock applied.</param>
/// <param name="Position">The position, with its provenance.</param>
public sealed record FusedMedia(Id<MediaItem> Media, CaptureTime? Taken, TimelinePosition? Position);

/// <summary>
/// What fusion derived (GEO.md §§3–6): the cameras' clocks and the media whose time or position changed. It runs with
/// the change that caused it, as one undo step, and never replaces a position set by hand.
/// </summary>
/// <param name="Clocks">All clocks, the manual ones included.</param>
/// <param name="Media">The media that changed.</param>
public sealed record UpdateFusion(ValueList<ClockOffset> Clocks, ValueList<FusedMedia> Media) : DocumentCommand
{
    /// <inheritdoc />
    public override string LabelKey => "Command.UpdateFusion";

    /// <inheritdoc />
    public override ValueList<Diagnostic> Validate(Project document)
    {
        foreach (var change in Media)
        {
            if (document.Library.FirstOrDefault(m => m.Id == change.Media) is not { } item) return Invalid(DiagnosticCodes.NotFound, change.Media.Value);
            if (Origin == CommandOrigin.Rebuild && item.Position is { Provenance: Provenance.Manual } && change.Position != item.Position) return Invalid(DiagnosticCodes.RebuildCannotOverride, change.Media.Value);
        }
        return Valid;
    }

    /// <inheritdoc />
    public override Applied Apply(Project document)
    {
        var map = Media.ToDictionary(m => m.Media);
        var before = document.Library.Where(m => map.ContainsKey(m.Id)).Select(m => new FusedMedia(m.Id, m.Taken, m.Position)).ToValueList();
        var library = document.Library.Select(m => map.TryGetValue(m.Id, out var f) ? m.WithPosition(f.Position) with { Taken = f.Taken } : m).ToValueList();
        var touched = Media.Select(m => m.Media.Value).Concat(Clocks.Concat(document.Clocks).Select(c => c.Id.Value)).Distinct().ToArray();
        return Done(document with { Clocks = Clocks, Library = library }, new UpdateFusion(document.Clocks, before), touched);
    }
}
