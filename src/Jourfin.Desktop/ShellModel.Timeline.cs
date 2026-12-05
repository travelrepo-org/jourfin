using System.Globalization;
using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Commands;
using Jourfin.Core.Model;
using Jourfin.Geo;
using Jourfin.Geo.Timeline;
using NodaTime;
using NodaTime.Text;

namespace Jourfin.Desktop;

/// <summary>One day of the Timeline (JOURFIN_UX §3, mockup Timeline): the plan, the tracks' coverage and the photos.</summary>
/// <param name="Date">The day, in its zone.</param>
/// <param name="Zone">The zone the day is in: the trip's that day, else the project's.</param>
/// <param name="Items">The trip's schedule items that day.</param>
/// <param name="Coverage">The stretches tracks recorded, as fractions of the day.</param>
/// <param name="Photos">The photos taken that day.</param>
/// <param name="Place">The place the day is mostly at, from the plan or the stay.</param>
public sealed record TimelineDay(LocalDate Date, DateTimeZone Zone, IReadOnlyList<TripItem> Items, IReadOnlyList<(double From, double To)> Coverage, IReadOnlyList<MediaItem> Photos, string? Place)
{
    /// <summary>When the day starts.</summary>
    public Instant Start => Date.AtStartOfDayInZone(Zone).ToInstant();

    /// <summary>When it ends.</summary>
    public Instant End => Date.PlusDays(1).AtStartOfDayInZone(Zone).ToInstant();

    /// <summary>The photos without a position.</summary>
    public IEnumerable<MediaItem> Unplaced => Photos.Where(p => p.Position is null);
}

/// <summary>The Timeline and the Map page (T09): days, cameras and clocks, placing photos by hand.</summary>
public sealed partial class ShellModel
{
    private (Project Document, TripPath Path)? path;

    /// <summary>What the Timeline shows: Days, Cameras or Whole.</summary>
    public string TimelineMode { get; set; } = "Days";

    /// <summary>The day the Timeline shows below its strip.</summary>
    public LocalDate? TimelineDate { get; set; }

    /// <summary>Where the Map page looks, kept across rebuilds; null fits the trip.</summary>
    public Jourfin.Rendering.Maps.MapCamera? MapCamera { get; set; }

    /// <summary>Photos chosen on the Map page's tray, to place at the crosshair.</summary>
    public List<Id<MediaItem>> TrayChosen { get; } = [];

    /// <summary>Whether there is anything to line up: a photo with a time, a timed track or a trip with dates.</summary>
    public bool HasTimes => Workspace?.Document is { } d && (d.Library.Any(m => m.Taken?.Instant is not null) || d.TripSnapshots.Any(t => t.Start is not null) || d.Recordings.Any(r => r.Span is not null));

    /// <summary>The trip path of the current document, for maps.</summary>
    public TripPath TripPath()
    {
        var d = Workspace!.Document;
        if (path is { } p && ReferenceEquals(p.Document, d)) return p.Path;
        var built = Workspace.Fusion.Path(d);
        path = (d, built);
        return built;
    }

    /// <summary>The zone of a day: the trip's that day, else the project's.</summary>
    /// <param name="date">The day.</param>
    public DateTimeZone ZoneOf(LocalDate date) =>
        Fusion.ZoneAt(Workspace!.Document.TripSnapshots, date) is { } id && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone ? zone : HistoryZone();

    /// <summary>The days of the Timeline: the trips' days, widened to every photo and track with a time.</summary>
    public IReadOnlyList<TimelineDay> TimelineDays()
    {
        var d = Workspace!.Document;
        var dates = new SortedSet<LocalDate>();
        foreach (var trip in d.TripSnapshots)
        {
            if (trip.Start is { } s && trip.End is { } e) for (var x = s; x <= e; x = x.PlusDays(1)) dates.Add(x);
        }
        var zone = HistoryZone();
        foreach (var m in d.Library) if (m.Taken?.Instant is { } t) dates.Add(LocalOf(t));
        foreach (var r in d.Recordings.Where(r => !r.ReferenceOnly.Value)) if (r.Span is { } span) for (var x = LocalOf(span.From); x <= LocalOf(span.To); x = x.PlusDays(1)) dates.Add(x);
        // A long gap of empty days between two trips is not drawn day by day.
        if (dates.Count > 0 && Period.Between(dates.Min, dates.Max, PeriodUnits.Days).Days > 120) dates = [.. dates.Where(x => d.TripSnapshots.Any(t => t.Start <= x && x <= t.End) || d.Library.Any(m => m.Taken?.Instant is { } t && LocalOf(t) == x))];

        var tracks = d.Tracks.Select(Built).ToList();
        var places = d.TripSnapshots.SelectMany(t => t.Places).GroupBy(p => p.Id).ToDictionary(g => g.Key, g => g.First());
        return [.. dates.Select(date =>
        {
            var z = ZoneOf(date);
            var start = date.AtStartOfDayInZone(z).ToInstant();
            var end = date.PlusDays(1).AtStartOfDayInZone(z).ToInstant();
            var items = d.TripSnapshots.SelectMany(t => t.Days.Where(x => x.Date == date).SelectMany(x => x.Items)).ToList();
            var coverage = new List<(double, double)>();
            foreach (var section in tracks.SelectMany(t => t.Sections))
            {
                var times = section.Select(p => p.Time).OfType<Instant>().Where(t => t >= start && t < end).ToList();
                if (times.Count < 2) continue;
                var length = (end - start).TotalSeconds;
                coverage.Add(((times.Min() - start).TotalSeconds / length, (times.Max() - start).TotalSeconds / length));
            }
            var photos = d.Library.Where(m => m.Taken?.Instant is { } t && t >= start && t < end).OrderBy(m => m.Taken!.Instant).ToList();
            var stay = d.TripSnapshots.SelectMany(t => t.Stays).FirstOrDefault(s => s.Nights.Contains(date));
            var place = items.Where(i => i.Place is not null).GroupBy(i => i.Place!.Value).OrderByDescending(g => g.Count()).Select(g => places.GetValueOrDefault(g.Key)?.Name).FirstOrDefault()
                ?? (stay is not null ? places.GetValueOrDefault(stay.Place)?.Name : null);
            return new TimelineDay(date, z, items, coverage, photos, place);
        })];

        LocalDate LocalOf(Instant t) => t.InZone(ZoneOf(t.InZone(zone).Date)).Date;
    }

    /// <summary>"+9 h 00 m 12 s": a clock offset for people.</summary>
    /// <param name="offset">The offset.</param>
    public string OffsetText(Duration offset)
    {
        if (offset == Duration.Zero) return "0";
        var sign = offset < Duration.Zero ? "−" : "+";
        var abs = offset < Duration.Zero ? -offset : offset;
        var text = $"{sign}{(int)abs.TotalHours} h";
        if (abs.Minutes != 0 || abs.Seconds != 0) text += $" {abs.Minutes:00} m";
        if (abs.Seconds != 0) text += $" {abs.Seconds:00} s";
        return text;
    }

    /// <summary>What a camera's clock is based on, in words: "Calibrated against 6 tracks · ±8 s".</summary>
    /// <param name="camera">The camera.</param>
    public string ClockBasisText(CameraClock camera) => camera.Clock switch
    {
        null when camera.WithOffset == camera.Photos => Strings["ClockOwnOffsets"],
        null => Strings["ClockUnknown"],
        { Basis: ClockBasis.Calibrated, Residual: { } r } => Strings.Format("ClockCalibratedResidual", (int)Math.Round(r.TotalSeconds)),
        { Basis: ClockBasis.Calibrated } => Strings["ClockCalibrated"],
        { Basis: ClockBasis.Manual, Anchors.Count: > 0 } c => c.Anchors.Count == 1 ? Strings["ClockOneAnchor"] : Strings.Format("ClockAnchors", c.Anchors.Count) + (c.Drift is { } drift ? " · " + Strings.Format("ClockDrift", (int)Math.Round(-drift.TotalSeconds)) : ""),
        { Basis: ClockBasis.Manual } => Strings["ClockManual"],
        _ => Strings.Format("ClockAssumed", camera.Clock.Zone ?? "UTC"),
    };

    /// <summary>Places photos by hand where they were dropped.</summary>
    /// <param name="media">The photos.</param>
    /// <param name="at">Where.</param>
    /// <param name="place">The trip place, when dropped on one.</param>
    public void PlaceMediaAt(IReadOnlyList<Id<MediaItem>> media, GeoPoint at, Guid? place = null)
    {
        if (media.Count == 0) return;
        if (Run(new PlaceMedia([.. media], new GeoPosition(at.Latitude, Geodesy.Normalize(at.Longitude)), place)))
        {
            TrayChosen.Clear();
            Interaction.Toast(media.Count == 1 ? Strings["PlacedOne"] : Strings.Format("PlacedMany", media.Count));
        }
    }

    /// <summary>Places photos at a place of a linked trip, such as the hotel.</summary>
    public void PlaceMediaAtPlace(IReadOnlyList<Id<MediaItem>> media, TripPlace place)
    {
        if (place.Latitude is { } lat && place.Longitude is { } lon) PlaceMediaAt(media, new GeoPoint(lat, lon), place.Id);
    }

    /// <summary>Takes away positions set by hand.</summary>
    public void ClearPlacementOf(IReadOnlyList<Id<MediaItem>> media)
    {
        var manual = media.Where(id => Workspace!.Document.Library.Any(m => m.Id == id && m.Position is { Provenance: Provenance.Manual })).ToValueList();
        if (manual.Count > 0) Run(new ClearPlacement(manual));
    }

    /// <summary>Asks for a camera's offset ("+7:00", or "+7" for whole hours) and sets it by hand in the zone of the trip.</summary>
    /// <param name="camera">The camera.</param>
    public async Task SetCameraOffsetAsync(string camera)
    {
        var d = Workspace!.Document;
        var current = d.Clocks.FirstOrDefault(c => c.Camera == camera);
        var text = await Interaction.PromptAsync(Strings.Format("SetOffsetTitle", camera), current is null ? "+0:00" : OffsetEditText(current.Offset));
        if (text is null) return;
        if (ParseOffset(text) is not { } offset)
        {
            Interaction.Toast(Strings["OffsetNotUnderstood"]);
            return;
        }
        var zone = current?.Zone ?? d.TripSnapshots.FirstOrDefault()?.Zone ?? HistoryZone().Id;
        Run(new SetCameraOffset(camera, current?.Basis == ClockBasis.Manual ? current.Id : Id<ClockOffset>.New(), offset, zone));
    }

    /// <summary>Gives a camera back to calibration.</summary>
    public void AutomaticClock(string camera)
    {
        if (Workspace!.Document.Clocks.FirstOrDefault(c => c.Camera == camera && c.Basis == ClockBasis.Manual) is { } manual) Run(new SetCameraOffset(camera, manual.Id, null, null));
    }

    /// <summary>Asks when a photo was taken, as local time of that day ("2027-04-03 09:14"), and anchors its camera's clock to it.</summary>
    /// <param name="media">The photo.</param>
    public async Task AnchorPhotoAsync(Id<MediaItem> media)
    {
        var d = Workspace!.Document;
        if (d.Library.FirstOrDefault(m => m.Id == media) is not { Taken.Wall: { } wall } item) return;
        var zone = ZoneOf(item.Taken?.Instant?.InUtc().Date ?? wall.Date);
        var shown = item.Taken?.Instant is { } t ? t.InZone(zone).LocalDateTime : wall;
        var text = await Interaction.PromptAsync(Strings.Format("AnchorTitle", item.Name, zone.Id), LocalDateTimePattern.CreateWithInvariantCulture("uuuu-MM-dd HH:mm").Format(shown));
        if (text is null) return;
        var parsed = LocalDateTimePattern.CreateWithInvariantCulture("uuuu-MM-dd HH:mm").Parse(text.Trim());
        if (!parsed.Success)
        {
            Interaction.Toast(Strings["TimeNotUnderstood"]);
            return;
        }
        Run(new AnchorPhoto(media, ClockIdFor(item.Camera!), parsed.Value.InZoneLeniently(zone).ToInstant()));
    }

    /// <summary>Anchors a photo to a schedule item it was taken during.</summary>
    public void AnchorPhotoToItem(Id<MediaItem> media, Guid item)
    {
        if (Workspace!.Document.Library.FirstOrDefault(m => m.Id == media) is { Camera: { } camera }) Run(new AnchorPhoto(media, ClockIdFor(camera), null, item));
    }

    /// <summary>Removes a photo's anchor.</summary>
    public void RemoveAnchor(Id<MediaItem> media)
    {
        if (Workspace!.Document.Library.FirstOrDefault(m => m.Id == media) is { Camera: { } camera }) Run(new AnchorPhoto(media, ClockIdFor(camera), null));
    }

    private Id<ClockOffset> ClockIdFor(string camera) =>
        Workspace!.Document.Clocks.FirstOrDefault(c => c.Camera == camera && c.Basis == ClockBasis.Manual)?.Id ?? Id<ClockOffset>.New();

    private static string OffsetEditText(Duration offset)
    {
        var sign = offset < Duration.Zero ? "-" : "+";
        var abs = offset < Duration.Zero ? -offset : offset;
        return $"{sign}{(int)abs.TotalHours}:{abs.Minutes:00}" + (abs.Seconds != 0 ? $":{abs.Seconds:00}" : "");
    }

    /// <summary>"+7", "+7:00", "-3:30", "+9:00:12" or "7 h".</summary>
    internal static Duration? ParseOffset(string text)
    {
        var t = text.Trim().Replace("−", "-", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).TrimEnd('h');
        var negative = t.StartsWith('-');
        t = t.TrimStart('+', '-');
        var parts = t.Split(':');
        if (parts.Length is < 1 or > 3 || parts.Any(p => !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _))) return null;
        var values = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        if (values[0] > 26 || values.Skip(1).Any(v => v > 59)) return null;
        var d = Duration.FromHours(values[0]) + Duration.FromMinutes(values.ElementAtOrDefault(1)) + Duration.FromSeconds(values.ElementAtOrDefault(2));
        return negative ? -d : d;
    }
}
