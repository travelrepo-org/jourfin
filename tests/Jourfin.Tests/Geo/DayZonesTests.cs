using Jourfin.Application.Timeline;
using Jourfin.Core;
using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Tests.Geo;

/// <summary>Days in the zone where the trip was that day (TRACKS.md §2.3): a trip from Tokyo on to Vancouver, across the date line.</summary>
public sealed class DayZonesTests
{
    private static readonly TripPlace Tokyo = new(new Guid("0195f36c-4d2c-7000-8000-000000011001"), "Hotel in Tokyo", null, 35.6812, 139.7671, "Asia/Tokyo");
    private static readonly TripPlace Vancouver = new(new Guid("0195f36c-4d2c-7000-8000-000000011002"), "Hotel in Vancouver", null, 49.2827, -123.1207, "America/Vancouver");

    /// <summary>Four nights in Tokyo, then three in Vancouver; the trip's own zone is Tokyo's.</summary>
    private static readonly TripSnapshot Trip = new()
    {
        Id = new Id<TripLink>(new Guid("0195f36c-4d2c-7000-8000-000000011000")),
        Title = "Spring in Japan and Canada",
        Start = new LocalDate(2027, 4, 2),
        End = new LocalDate(2027, 4, 9),
        Zone = "Asia/Tokyo",
        Places = [Tokyo, Vancouver],
        Stays =
        [
            new TripStay(Guid.CreateVersion7(), Tokyo.Id, [new LocalDate(2027, 4, 2), new LocalDate(2027, 4, 3), new LocalDate(2027, 4, 4), new LocalDate(2027, 4, 5)]),
            new TripStay(Guid.CreateVersion7(), Vancouver.Id, [new LocalDate(2027, 4, 6), new LocalDate(2027, 4, 7), new LocalDate(2027, 4, 8)]),
        ],
    };

    private static readonly DayZones Zones = new([Trip], DateTimeZoneProviders.Tzdb["Europe/Berlin"]);

    [Fact]
    public void ADayInVancouverRunsFromMidnightToMidnightInVancouver()
    {
        // 7 April in Vancouver (summer time, UTC−7): 07:00 UTC to 07:00 UTC the next day.
        Assert.Equal(new TimeRange(Instant.FromUtc(2027, 4, 7, 7, 0), Instant.FromUtc(2027, 4, 8, 7, 0)), Zones.Days(new LocalDate(2027, 4, 7), new LocalDate(2027, 4, 7)));
        // 4 April in Tokyo (UTC+9).
        Assert.Equal(new TimeRange(Instant.FromUtc(2027, 4, 3, 15, 0), Instant.FromUtc(2027, 4, 4, 15, 0)), Zones.Days(new LocalDate(2027, 4, 4), new LocalDate(2027, 4, 4)));
    }

    [Fact]
    public void TheWholeTripStartsInTokyoAndEndsInVancouver()
    {
        var range = Zones.Days(Trip.Start!.Value, Trip.End!.Value);
        Assert.Equal(Instant.FromUtc(2027, 4, 1, 15, 0), range.From);
        // The day after the last in Vancouver, not in Tokyo: sixteen hours later than Tokyo's zone alone would say.
        Assert.Equal(Instant.FromUtc(2027, 4, 10, 7, 0), range.To);
    }

    [Fact]
    public void AMomentFallsOnTheDayWhereTheTripWas()
    {
        // 18:00 on 7 April in Vancouver is already 8 April in Tokyo; the day is Vancouver's.
        Assert.Equal(new LocalDate(2027, 4, 7), Zones.DateOf(Instant.FromUtc(2027, 4, 8, 1, 0)));
        Assert.Equal("America/Vancouver", Zones.Local(Instant.FromUtc(2027, 4, 8, 1, 0)).Zone.Id);
        // Outside the trip the fallback zone counts.
        Assert.Equal(DateTimeZoneProviders.Tzdb["Europe/Berlin"], Zones.ZoneOf(new LocalDate(2027, 5, 1)));
    }
}
