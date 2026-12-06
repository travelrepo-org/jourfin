using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Application.Timeline;

/// <summary>
/// The zone of each calendar day: where the trip was that day (the night's stay, else the day's items, else the
/// trip's zone, as fusion takes it), and a fallback for days outside every trip. A trip from Japan on to Canada
/// has its Tokyo days in Asia/Tokyo and its Vancouver days in America/Vancouver, so "this day" means the same
/// day there as it did for the traveller.
/// </summary>
/// <param name="trips">The linked trips' snapshots.</param>
/// <param name="fallback">The zone of days outside every trip: the first trip's, else this computer's.</param>
public sealed class DayZones(IReadOnlyList<TripSnapshot> trips, DateTimeZone fallback)
{
    /// <summary>The zone for days outside every trip.</summary>
    public DateTimeZone Fallback => fallback;

    /// <summary>The zone of a day.</summary>
    /// <param name="date">The day.</param>
    public DateTimeZone ZoneOf(LocalDate date) =>
        Fusion.ZoneAt(trips, date) is { } id && DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone ? zone : fallback;

    /// <summary>The day a moment falls on, in the zone of that day.</summary>
    /// <param name="at">The moment.</param>
    public LocalDate DateOf(Instant at) => at.InZone(ZoneOf(at.InZone(fallback).Date)).Date;

    /// <summary>The moment in the zone of its day, for showing times.</summary>
    /// <param name="at">The moment.</param>
    public ZonedDateTime Local(Instant at) => at.InZone(ZoneOf(DateOf(at)));

    /// <summary>
    /// The days from <paramref name="first"/> to <paramref name="last"/>, both whole: from midnight of the first in its zone
    /// to midnight after the last in the last day's zone.
    /// </summary>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day.</param>
    public TimeRange Days(LocalDate first, LocalDate last) =>
        new(first.AtStartOfDayInZone(ZoneOf(first)).ToInstant(), last.PlusDays(1).AtStartOfDayInZone(ZoneOf(last)).ToInstant());
}
