using System.Security.Cryptography;
using System.Text;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Timeline;
using Jourfin.Geo.Tracks;
using NodaTime;

namespace Jourfin.Application.Timeline;

/// <summary>What fusion found about one camera, for the Timeline's cameras and the inspector.</summary>
/// <param name="Camera">The camera.</param>
/// <param name="Clock">Its clock, or null when its files carry their offsets or nothing is known.</param>
/// <param name="Photos">How many photos it took.</param>
/// <param name="WithGps">How many of them have their own fix.</param>
/// <param name="WithOffset">How many carry their UTC offset in the file.</param>
public sealed record CameraClock(string Camera, ClockOffset? Clock, int Photos, int WithGps, int WithOffset);

/// <summary>
/// Fusion (GEO.md §§3–6) as one step after every change: the cameras' clocks, the corrected times, the trip path and
/// every photo's place. It returns the <see cref="UpdateFusion"/> that brings the project there, or null when it already
/// is. Manual clocks and positions are inputs, never outputs. Pure given the project; built tracks are cached by key.
/// </summary>
public sealed class Fusion
{
    private readonly Dictionary<string, BuiltTrack> built = [];
    private bool ran;

    /// <summary>Thresholds of the path.</summary>
    public FusionOptions Options { get; init; } = FusionOptions.Default;

    /// <summary>
    /// For <see cref="CommandBus.Follow"/>: runs when a change touched what fusion reads (media times and fixes, manual
    /// positions, clocks, tracks, recordings, trips), and once for the first change of a session.
    /// </summary>
    /// <param name="before">The project before the change.</param>
    /// <param name="after">The project after it.</param>
    public DocumentCommand? Follow(Project before, Project after)
    {
        if (ran && !Changed(before, after)) return null;
        ran = true;
        return Run(after);
    }

    /// <summary>What fusion changes in a project, or null when nothing.</summary>
    /// <param name="project">The project.</param>
    public UpdateFusion? Run(Project project)
    {
        var (clocks, media) = Compute(project);
        var changed = media.Where(m => project.Library.First(x => x.Id == m.Media) is var item && (item.Taken != m.Taken || item.Position != m.Position)).ToValueList();
        var clocksChanged = !Order(clocks).SequenceEqual(Order(project.Clocks));
        if (changed.Count == 0 && !clocksChanged) return null;
        return new UpdateFusion(clocks, changed) { Origin = CommandOrigin.Rebuild };
    }

    /// <summary>The trip path of a project, for maps and the Timeline.</summary>
    /// <param name="project">The project.</param>
    public TripPath Path(Project project) => new(Tracks(project), project.TripSnapshots, Anchors(project.Library), Options);

    /// <summary>The cameras of a project with their clocks, most photos first.</summary>
    /// <param name="project">The project.</param>
    public static IReadOnlyList<CameraClock> Cameras(Project project) =>
        [.. project.Library.Where(m => m.Camera is not null && FromClock(m)).GroupBy(m => m.Camera!)
            .Select(g => new CameraClock(g.Key, project.Clocks.FirstOrDefault(c => c.Camera == g.Key), g.Count(), g.Count(m => m.Fix is not null), g.Count(m => Recorded(m.Taken!) is not null)))
            .OrderByDescending(c => c.Photos).ThenBy(c => c.Camera, StringComparer.Ordinal)];

    /// <summary>A camera's clock is only assumed from the trip's zone.</summary>
    public const string ClockAssumedCode = "clock.assumed";

    /// <summary>A photo's own GPS fix is far from the measured track at its time; the track's place is used.</summary>
    public const string FixDisagreesCode = "media.fix-disagrees";

    /// <summary>
    /// What the bell says about fusion: cameras whose clocks are only assumed, and photos whose own fix the track
    /// contradicts. Warnings, never errors; each points at what to check.
    /// </summary>
    /// <param name="project">The project.</param>
    public static ValueList<Diagnostic> Checks(Project project)
    {
        var checks = new List<Diagnostic>();
        foreach (var camera in Cameras(project).Where(c => c.Clock is { Basis: ClockBasis.Assumed }))
        {
            checks.Add(Diagnostic.Warning(ClockAssumedCode, camera.Clock!.Id.Value, "Diagnostic.ClockAssumed", camera.Camera, camera.Clock.Zone ?? "UTC", camera.Photos.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        foreach (var m in project.Library.Where(m => m.Gps is not null && m.Position is { Provenance: not Provenance.Manual, From: not null }))
        {
            var km = Geodesy.DistanceKm(new GeoPoint(m.Gps!.Latitude, m.Gps.Longitude), new GeoPoint(m.Position!.Latitude, m.Position.Longitude));
            checks.Add(Diagnostic.Warning(FixDisagreesCode, m.Id.Value, "Diagnostic.MediaFixDisagrees", m.Name, km.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)));
        }
        return checks.ToValueList();
    }

    /// <summary>
    /// A time from a camera's clock, which fusion corrects: a wall time, uncalibrated, calibrated or with its offset.
    /// Times in UTC, days and unknown times are left as they are.
    /// </summary>
    private static bool FromClock(MediaItem m) => m.Taken is { Wall: not null, Basis: TimeBasis.LocalUncalibrated or TimeBasis.LocalCalibrated or TimeBasis.Zoned };

    /// <summary>The offset a file recorded; for files from before it was kept, read back from a zoned time.</summary>
    private static Offset? Recorded(CaptureTime taken) =>
        taken.Recorded ?? (taken is { Basis: TimeBasis.Zoned, Wall: { } wall, Instant: { } at } ? Offset.FromSeconds((int)(wall.InUtc().ToInstant() - at).TotalSeconds) : null);

    private (ValueList<ClockOffset> Clocks, List<FusedMedia> Media) Compute(Project project)
    {
        var tracks = Tracks(project);
        var measured = new TripPath(tracks, [], [], Options);
        var trips = project.TripSnapshots;
        var clocks = new List<ClockOffset>();
        var timed = project.Library.ToDictionary(m => m.Id, m => m.Taken);

        foreach (var group in project.Library.Where(m => m.Camera is not null && FromClock(m)).GroupBy(m => m.Camera!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var camera = group.Key;
            var photos = group.ToList();
            var existing = project.Clocks.FirstOrDefault(c => c.Camera == camera && c.Basis == ClockBasis.Manual) ?? project.Clocks.FirstOrDefault(c => c.Camera == camera);
            var id = existing?.Id ?? new Id<ClockOffset>(StableId("clock:" + camera));
            var automatic = Automatic(camera, id, photos.Where(p => Recorded(p.Taken!) is null).ToList(), measured, trips);
            var clock = existing is { Basis: ClockBasis.Manual } manual ? FromAnchors(manual, photos, automatic, trips) : automatic;
            if (clock is not null) clocks.Add(clock);
            foreach (var p in photos) timed[p.Id] = Corrected(p.Taken!, clock, trips);
        }
        // Manual clocks of cameras without photos stay, so taking photos out and in again keeps the setting.
        clocks.AddRange(project.Clocks.Where(c => c.Basis == ClockBasis.Manual && !clocks.Any(x => x.Camera == c.Camera)));
        foreach (var m in project.Library.Where(m => m.Camera is null && FromClock(m) && Recorded(m.Taken!) is null))
        {
            timed[m.Id] = Corrected(m.Taken!, null, trips);
        }

        var corrected = project.Library.Select(m => m with { Taken = timed[m.Id] }).ToList();
        var path = new TripPath(tracks, trips, Anchors(corrected), Options);
        var placed = MediaPlacer.Place(corrected, path);
        return (clocks.ToValueList(), [.. corrected.Zip(placed).Select(x => new FusedMedia(x.First.Id, x.First.Taken, x.Second.Position))]);
    }

    /// <summary>A camera's automatic clock: calibrated, else assumed in the trip's zone, else none.</summary>
    private static ClockOffset? Automatic(string camera, Id<ClockOffset> id, List<MediaItem> photos, TripPath measured, IReadOnlyList<TripSnapshot> trips)
    {
        if (photos.Count == 0) return null;
        if (ClockCalibrator.Estimate(photos, measured, trips) is { } estimate)
        {
            var reference = estimate.Anchor is { } a ? photos.First(p => p.Id == a.Media).Taken!.Wall!.Value : photos.Min(p => p.Taken!.Wall!.Value);
            var zone = ZoneAt(trips, (reference.InUtc().ToInstant() - estimate.ClockUtcOffset).InUtc().Date);
            return ClockOffset.FromUtcOffset(id, camera, estimate.ClockUtcOffset, null, reference, zone, ClockBasis.Calibrated) with { Anchor = estimate.Anchor, Residual = estimate.Residual };
        }
        var first = photos.Min(p => p.Taken!.Wall!.Value);
        return ZoneAt(trips, first.Date) is { } assumed ? new ClockOffset { Id = id, Camera = camera, Offset = Duration.Zero, Zone = assumed, Basis = ClockBasis.Assumed } : null;
    }

    /// <summary>A manual clock: from its anchors when it has some, else as it was set.</summary>
    private static ClockOffset FromAnchors(ClockOffset manual, List<MediaItem> photos, ClockOffset? automatic, IReadOnlyList<TripSnapshot> trips)
    {
        if (manual.Anchors.Count == 0) return manual;
        var points = new List<(LocalDateTime Wall, Instant At)>();
        foreach (var anchor in manual.Anchors)
        {
            if (photos.FirstOrDefault(p => p.Id == anchor.Media)?.Taken?.Wall is not { } wall) continue;
            var at = anchor.At;
            if (at is null && anchor.Item is { } itemId && trips.SelectMany(t => t.Items).FirstOrDefault(i => i.Id == itemId) is { Start: { } s } item)
            {
                // "Taken during this visit": the time it would have otherwise, moved into the visit as little as possible.
                var guess = automatic is not null ? automatic.Apply(wall) : wall.InUtc().ToInstant();
                var end = item.End ?? s;
                at = guess < s ? s : guess > end ? end : guess;
            }
            if (at is { } instant) points.Add((wall, instant));
        }
        if (ClockCalibrator.FromAnchors(points) is not { } fit) return manual;
        var zone = manual.Zone ?? ZoneAt(trips, points[0].At.InUtc().Date);
        return ClockOffset.FromUtcOffset(manual.Id, manual.Camera, fit.ClockUtcOffset, fit.DriftPerDay, fit.Reference, zone, ClockBasis.Manual) with { Anchors = manual.Anchors };
    }

    /// <summary>A capture time with a clock applied; a time the file dated with its offset keeps it unless the clock is manual.</summary>
    private static CaptureTime Corrected(CaptureTime taken, ClockOffset? clock, IReadOnlyList<TripSnapshot> trips)
    {
        var wall = taken.Wall!.Value;
        if (clock is { Basis: ClockBasis.Manual or ClockBasis.Calibrated })
        {
            if (clock.Basis == ClockBasis.Calibrated && Recorded(taken) is { } own) return taken with { Clock = null, Instant = wall.WithOffset(own).ToInstant(), Confidence = TimeConfidence.Exact, Basis = TimeBasis.Zoned, Recorded = own };
            return taken with { Clock = clock.Id, Instant = clock.Apply(wall), Confidence = TimeConfidence.Exact, Basis = TimeBasis.LocalCalibrated };
        }
        if (Recorded(taken) is { } recorded) return taken with { Clock = null, Instant = wall.WithOffset(recorded).ToInstant(), Confidence = TimeConfidence.Exact, Basis = TimeBasis.Zoned, Recorded = recorded };
        // Assumed: the camera showed the local time of wherever the trip was that day.
        var zone = ZoneAt(trips, wall.Date) ?? clock?.Zone;
        return zone is not null && DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) is { } tz
            ? taken with { Clock = clock?.Id, Instant = wall.InZoneLeniently(tz).ToInstant(), Confidence = TimeConfidence.Hour, Basis = TimeBasis.LocalUncalibrated }
            : taken with { Clock = null, Instant = null, Confidence = TimeConfidence.Hour, Basis = TimeBasis.LocalUncalibrated };
    }

    /// <summary>
    /// The zone of the trip on a day: the zone of the night's stay, else of the day's first item with a zone, else of
    /// the stay of the night before (the day of leaving starts there), else the trip's; a day before or after a trip
    /// counts as its first or last. Null outside every trip.
    /// </summary>
    public static string? ZoneAt(IReadOnlyList<TripSnapshot> trips, LocalDate date)
    {
        foreach (var trip in trips)
        {
            if (trip.Start is not { } start || trip.End is not { } end || date < start.PlusDays(-1) || date > end.PlusDays(1)) continue;
            var places = trip.Places.ToDictionary(p => p.Id);
            if (trip.Stays.FirstOrDefault(s => s.Nights.Contains(date)) is { } stay && places.TryGetValue(stay.Place, out var place) && place.Zone is not null) return place.Zone;
            if (trip.Days.FirstOrDefault(d => d.Date == date)?.Items.FirstOrDefault(i => i.Zone is not null)?.Zone is { } itemZone) return itemZone;
            if (trip.Stays.FirstOrDefault(s => s.Nights.Contains(date.PlusDays(-1))) is { } before && places.TryGetValue(before.Place, out var last) && last.Zone is not null) return last.Zone;
            if (trip.Zone is not null) return trip.Zone;
        }
        return null;
    }

    private IReadOnlyList<PathTrack> Tracks(Project project)
    {
        var result = new List<PathTrack>();
        var keys = new HashSet<string>();
        foreach (var track in project.Tracks)
        {
            var key = TrackBuilder.Key(track, project);
            keys.Add(key);
            if (!built.TryGetValue(key, out var b)) built[key] = b = TrackBuilder.Instance.Build(track, project);
            result.Add(new PathTrack(track.Id.Value, b));
        }
        foreach (var stale in built.Keys.Where(k => !keys.Contains(k)).ToList()) built.Remove(stale);
        return result;
    }

    private static List<ManualAnchor> Anchors(IEnumerable<MediaItem> media) =>
        [.. media.Where(m => m.Position is { Provenance: Provenance.Manual } && m.Taken?.Instant is not null)
            .Select(m => new ManualAnchor(m.Taken!.Instant!.Value, new GeoPoint(m.Position!.Latitude, m.Position.Longitude), m.Id.Value))];

    /// <summary>Whether a change touched anything fusion reads.</summary>
    private static bool Changed(Project before, Project after) =>
        !ReferenceEquals(before.Tracks, after.Tracks) && before.Tracks != after.Tracks
        || !ReferenceEquals(before.Recordings, after.Recordings) && before.Recordings != after.Recordings
        || !ReferenceEquals(before.TripSnapshots, after.TripSnapshots) && before.TripSnapshots != after.TripSnapshots
        || !ReferenceEquals(before.Clocks, after.Clocks) && before.Clocks != after.Clocks
        || !ReferenceEquals(before.Library, after.Library) && !Inputs(before.Library).SequenceEqual(Inputs(after.Library));

    private static IEnumerable<object?> Inputs(ValueList<MediaItem> library) =>
        library.Select(m => (object?)(m.Id, m.Camera, m.Taken?.Wall, m.Taken?.Recorded, m.Fix, m.Position?.Provenance == Provenance.Manual ? m.Position : null, m.Taken?.Wall is null ? m.Taken?.Instant : null));

    private static IEnumerable<ClockOffset> Order(IEnumerable<ClockOffset> clocks) => clocks.OrderBy(c => c.Camera, StringComparer.Ordinal).ThenBy(c => c.Id.Value);

    /// <summary>The same id for the same camera on every computer, so fusion run twice gives the same clocks.</summary>
    private static Guid StableId(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
