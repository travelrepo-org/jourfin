using Jourfin.Core;
using Jourfin.Core.Model;
using Jourfin.Tests.Format;
using Jourfin.Trip;
using NodaTime;

namespace Jourfin.Tests.Trips;

/// <summary>Reading TravelRepo trips into snapshots (T04 §1): days, places, legs, stays, people and attachments.</summary>
public sealed class TripReaderTests
{
    private static readonly Id<TripLink> Link = new(new Guid("0195f36c-4d2c-7000-8000-0000000c0001"));

    [Fact]
    public async Task TheSampleTripHasEightDaysItsPlacesTwoFlightsAndTheTrains()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "Spring in Japan");
        var (_, ids) = await TripFixtures.SpringInJapanAsync(folder, TestContext.Current.CancellationToken);

        var read = await new TripReader(TripFixtures.Backend).ReadAsync(folder, Link, cancellation: TestContext.Current.CancellationToken);
        var trip = read.Snapshot;
        Assert.False(read.Unsaved);
        Assert.Equal("main", read.Variant);
        Assert.Matches("^[0-9a-f]{40}$", read.Commit!);
        Assert.Null(read.Remote);

        Assert.Equal(("Spring in Japan", "Asia/Tokyo"), (trip.Title, trip.Zone));
        Assert.Equal(Enumerable.Range(0, 8).Select(TripFixtures.SpringStart.PlusDays), trip.Days.Select(d => d.Date));
        Assert.Equal((TripFixtures.SpringStart, TripFixtures.SpringStart.PlusDays(7)), (trip.Start!.Value, trip.End!.Value));
        Assert.Equal(["Alex", "Sam"], trip.People.Select(p => p.Name));
        Assert.Equal(18, trip.Places.Count);
        Assert.Equal("ホテルグレイスリー新宿", trip.Places.Single(p => p.Id == ids.Gracery).LocalName);
        Assert.Equal("Europe/Berlin", trip.Places.Single(p => p.Name == "Frankfurt Airport").Zone);

        Assert.Equal(["flight", "train", "train", "train", "flight"], trip.Legs.Select(l => l.Kind));
        var outbound = trip.Legs.Single(l => l.Id == ids.Outbound);
        Assert.Equal(Instant.FromUtc(2027, 4, 2, 11, 20), outbound.Start);   // 13:20 in Frankfurt, summer time
        Assert.Equal(Instant.FromUtc(2027, 4, 2, 23, 35), outbound.End);     // 08:35 the next morning in Tokyo

        // The flight leaves on day 0 in Frankfurt; it is listed on that day, with its own zone.
        var flight = Assert.Single(trip.Days[0].Items);
        Assert.Equal(("transport", "Europe/Berlin"), (flight.Kind, flight.Zone));
        Assert.Equal(2, trip.Stays.Count);
        Assert.Equal(3, trip.Stays[0].Nights.Count);
        Assert.Equal(TripFixtures.SpringStart.PlusDays(1), trip.Stays[0].Nights[0]);

        var day3 = trip.Days[3];
        var falls = day3.Items.Single(i => i.Id == ids.KegonFalls);
        Assert.Equal("nature", falls.Kind);
        var gpx = Assert.Single(falls.Files);
        Assert.Equal(("kegon-falls.gpx", "application/gpx+xml", (long)TripFixtures.KegonGpx.Length), (gpx.Name, gpx.MediaType, gpx.Length));
        Assert.NotNull(falls.Parent);
        Assert.Contains(day3.Items, i => i.Precision == "group" && i.Title == "Day trip to Nikko");
        Assert.Equal([ids.Sam], trip.Items.Single(i => i.Id == ids.Tea).People);
        Assert.Equal("day_part", trip.Days[4].Items.Single(i => i.Title == "Fushimi Inari gates").Precision);
        Assert.Equal("all_day", Assert.Single(trip.Days[6].Items).Precision);
        Assert.Equal("Onsen evening?", Assert.Single(trip.Unscheduled).Title);

        // The same trip gives the same snapshot.
        Assert.Equal(trip, (await new TripReader(TripFixtures.Backend).ReadAsync(folder, Link, cancellation: TestContext.Current.CancellationToken)).Snapshot);
    }

    [Fact]
    public async Task UnsavedChangesAreReadOnlyWhenAsked()
    {
        using var temp = new TempFolder();
        var folder = Path.Combine(temp.Path, "Spring in Japan");
        var (git, ids) = await TripFixtures.SpringInJapanAsync(folder, TestContext.Current.CancellationToken);
        await TripFixtures.ChangeAsync(git, ids.Tea, e => e.Data["title"] = "Tea ceremony in Gion", "", version: false, TestContext.Current.CancellationToken);
        var reader = new TripReader(TripFixtures.Backend);
        Assert.True(await reader.HasUnsavedChangesAsync(folder, TestContext.Current.CancellationToken));
        Assert.Equal("Tea ceremony", (await reader.ReadAsync(folder, Link, cancellation: TestContext.Current.CancellationToken)).Snapshot.Items.Single(i => i.Id == ids.Tea).Title);
        var unsaved = await reader.ReadAsync(folder, Link, unsaved: true, TestContext.Current.CancellationToken);
        Assert.True(unsaved.Unsaved);
        Assert.Equal("Tea ceremony in Gion", unsaved.Snapshot.Items.Single(i => i.Id == ids.Tea).Title);
    }

    [Fact]
    public async Task HamburgKeepsTheRepeatedHourAndNewZealandCrossesTheDateLine()
    {
        using var temp = new TempFolder();
        var reader = new TripReader(TripFixtures.Backend);
        var hamburg = Path.Combine(temp.Path, "Autumn in Hamburg");
        await TripFixtures.AutumnInHamburgAsync(hamburg, TestContext.Current.CancellationToken);
        var autumn = (await reader.ReadAsync(hamburg, Link, cancellation: TestContext.Current.CancellationToken)).Snapshot;
        var walk = autumn.Items.Single(i => i.Title == "Speicherstadt by night");
        Assert.Equal(Instant.FromUtc(2027, 10, 31, 1, 30), walk.Start);       // the second 02:30, at UTC+1
        Assert.Equal(new LocalDate(2027, 10, 31), walk.Date);

        var nz = Path.Combine(temp.Path, "Summer in New Zealand");
        await TripFixtures.SummerInNewZealandAsync(nz, TestContext.Current.CancellationToken);
        var summer = (await reader.ReadAsync(nz, Link, cancellation: TestContext.Current.CancellationToken)).Snapshot;
        Assert.Equal(["ferry", "flight", "flight"], summer.Legs.Select(l => l.Kind));
        var pacific = summer.Legs[2];
        Assert.True(pacific.End > pacific.Start, "lands after it leaves, though the date stays the same");
        Assert.Equal(Duration.FromHours(13), pacific.End!.Value - pacific.Start!.Value);
        Assert.Equal("Vancouver International Airport", summer.Places.Single(p => p.Id == pacific.To).Name);
    }

    [Theory]
    [InlineData("https://alex-travels:secret@example.com/trips/spring.git", "https://example.com/trips/spring.git")]
    [InlineData("https://example.com/trips/spring.git", "https://example.com/trips/spring.git")]
    [InlineData("ssh://git@example.com/trips/spring.git", "ssh://git@example.com/trips/spring.git")]
    [InlineData("git@example.com:trips/spring.git", "git@example.com:trips/spring.git")]
    public void RemotesNeverKeepAPassword(string url, string expected) => Assert.Equal(expected, TripReader.WithoutCredentials(url));
}
