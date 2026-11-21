using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using NodaTime;
using TravelRepo.Core;
using TravelRepo.Git;
using TravelRepo.Repository;

namespace Jourfin.Tests.Trips;

/// <summary>
/// The trip fixtures of T04 (tests/fixtures/trips/README.md), built as real TravelRepo repositories with TravelRepo's own
/// writer and real Git: the sample trip "Spring in Japan" (tests/example-data.yaml), "Autumn in Hamburg" across the
/// end of summer time, and "Summer in New Zealand" with the Picton ferry and a flight across the date line to
/// Vancouver. Each has a few synthetic attachments. Everything is made up.
/// </summary>
public static class TripFixtures
{
    /// <summary>Day 0 of the sample trip, a Friday, as in the photos of the media tests.</summary>
    public static readonly LocalDate SpringStart = new(2027, 4, 2);

    /// <summary>A synthetic GPX of the walk to Kegon Falls, attached to that item.</summary>
    public static readonly byte[] KegonGpx = Encoding.UTF8.GetBytes("""
        <?xml version="1.0" encoding="UTF-8"?>
        <gpx version="1.1" creator="Jourfin tests" xmlns="http://www.topografix.com/GPX/1/1">
          <trk><name>Kegon Falls</name><trkseg>
            <trkpt lat="36.7395" lon="139.5030"><ele>1270</ele><time>2027-04-05T04:30:00Z</time></trkpt>
            <trkpt lat="36.7389" lon="139.5022"><ele>1268</ele><time>2027-04-05T04:40:00Z</time></trkpt>
            <trkpt lat="36.7383" lon="139.5014"><ele>1266</ele><time>2027-04-05T04:50:00Z</time></trkpt>
          </trkseg></trk>
        </gpx>
        """);

    /// <summary>A 1 × 1 PNG standing in for a ticket photo.</summary>
    public static readonly byte[] TicketPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    /// <summary>The Git backend the fixtures and the reader use.</summary>
    public static IGitBackend Backend { get; } = new GitCliBackend();

    /// <summary>Builds a trip in <paramref name="folder"/> and records its first version.</summary>
    public static async Task<GitRepository> CreateAsync(string folder, Entity manifest, Func<Builder, Task>? build, CancellationToken cancellation = default)
    {
        var repo = new TravelRepository(folder, Path.Combine(folder + ".recovery"));
        await repo.InitializeAsync(manifest, cancellation);
        var builder = new Builder();
        if (build is not null) await build(builder);
        await repo.ApplyAsync(await repo.ReadAsync(cancellation), builder.Edits, cancellation, builder.Resources);
        var git = new GitRepository(repo, Backend);
        await git.InitializeAsync("Alex", "alex@example.com", cancellation);
        return git;
    }

    /// <summary>Changes one entity of a trip and, unless <paramref name="version"/> is false, records a version.</summary>
    public static async Task ChangeAsync(GitRepository git, Guid id, Action<Entity> change, string message, bool version = true, CancellationToken cancellation = default)
    {
        var state = await git.Repository.ReadAsync(cancellation);
        var entity = state.Trip.Find(id)!.Copy();
        change(entity);
        await git.Repository.ApplyAsync(state, [new EntityEdit(id, entity)], cancellation);
        if (version) await git.CreateVersionAsync(message, ct: cancellation);
    }

    /// <summary>The sample trip "Spring in Japan".</summary>
    public static async Task<(GitRepository Git, SpringIds Ids)> SpringInJapanAsync(string folder, CancellationToken cancellation = default)
    {
        var manifest = Entity.CreateTrip("Spring in Japan", "en", "Asia/Tokyo");
        SpringIds ids = null!;
        var git = await CreateAsync(folder, manifest, b =>
        {
            var start = SpringStart;
            string D(int day, string time) => start.PlusDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T" + time + ":00";
            JsonObject Zoned(int day, string time, string zone = "Asia/Tokyo") => new ZonedTime(D(day, time), zone).ToJson();
            JsonObject Exact(int day, string from, int endDay, string to, string zone = "Asia/Tokyo", string? endZone = null) =>
                new() { ["precision"] = "exact", ["start"] = Zoned(day, from, zone), ["end"] = Zoned(endDay, to, endZone ?? zone) };
            JsonObject OnDay(string precision, int day, string? part = null)
            {
                var time = new JsonObject { ["precision"] = precision, ["date"] = start.PlusDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
                if (part is not null) { time["day_part"] = part; time["timezone"] = "Asia/Tokyo"; }
                return time;
            }

            var alex = b.Person("Alex");
            var sam = b.Person("Sam");
            manifest.Data["participants"] = new JsonArray(alex.Id.ToString(), sam.Id.ToString());
            var fra = b.Place("Frankfurt Airport", 50.0379, 8.5622, "Europe/Berlin");
            var hnd = b.Place("Tokyo Haneda Airport", 35.5494, 139.7798);
            var gracery = b.Place("Hotel Gracery Shinjuku", 35.6950, 139.7020);
            gracery.Data["local_name"] = "ホテルグレイスリー新宿";
            var omoide = b.Place("Omoide Yokocho", 35.6929, 139.6996);
            var tsukiji = b.Place("Tsukiji Outer Market", 35.6654, 139.7707);
            var sensoji = b.Place("Senso-ji", 35.7148, 139.7967);
            var teamlab = b.Place("teamLab Planets", 35.6491, 139.7898);
            var ginza = b.Place("Ginza", 35.6717, 139.7650);
            var toshogu = b.Place("Nikko Toshogu", 36.7581, 139.5989);
            var kegon = b.Place("Kegon Falls", 36.7383, 139.5014);
            var tokyoStation = b.Place("Tokyo Station", 35.6812, 139.7671);
            var kyotoStation = b.Place("Kyoto Station", 34.9858, 135.7588);
            var ryokan = b.Place("Ryokan in Gion", 35.0037, 135.7788);
            var inari = b.Place("Fushimi Inari Taisha", 34.9671, 135.7727);
            var bamboo = b.Place("Arashiyama Bamboo Grove", 35.0170, 135.6713);
            var nishiki = b.Place("Nishiki Market", 35.0050, 135.7649);
            var nara = b.Place("Nara Park", 34.6851, 135.8430);
            var kix = b.Place("Kansai Airport", 34.4320, 135.2304);

            var outbound = b.Transport("Flight to Tokyo", Exact(0, "13:20", 1, "08:35", "Europe/Berlin", "Asia/Tokyo"), "flight", fra, hnd);
            b.Stay("Hotel Gracery Shinjuku", gracery, Zoned(1, "15:00"), Zoned(4, "11:00"));
            b.Item("Explore Shinjuku", Exact(1, "16:00", 1, "18:00"), "sightseeing", gracery);
            b.Item("Dinner at Omoide Yokocho", Exact(1, "19:30", 1, "21:00"), "food", omoide);
            b.Item("Breakfast at Tsukiji", Exact(2, "08:30", 2, "10:00"), "food", tsukiji);
            b.Item("Senso-ji and Asakusa", Exact(2, "11:00", 2, "13:00"), "culture", sensoji);
            var planets = b.Item("teamLab Planets", Exact(2, "15:30", 2, "17:30"), "culture", teamlab);
            b.Attach(planets, "teamlab-ticket.png", "image/png", TicketPng);
            b.Item("Dinner in Ginza", new JsonObject { ["precision"] = "approximate", ["start"] = Zoned(2, "19:00"), ["end"] = Zoned(2, "21:00") }, "food", ginza);
            var trainOut = b.Transport("Train to Nikko", Exact(3, "08:10", 3, "10:00"), "train", tokyoStation, toshogu);
            var shrine = b.Item("Toshogu Shrine", Exact(3, "10:30", 3, "12:30"), "culture", toshogu);
            var falls = b.Item("Kegon Falls", Exact(3, "13:30", 3, "15:00"), "nature", kegon);
            b.Attach(falls, "kegon-falls.gpx", "application/gpx+xml", KegonGpx);
            var trainBack = b.Transport("Train back to Tokyo", Exact(3, "16:30", 3, "18:20"), "train", toshogu, tokyoStation);
            var nikko = b.Item("Day trip to Nikko", null, "nature");
            nikko.Data["children"] = new JsonArray(trainOut.Id.ToString(), shrine.Id.ToString(), falls.Id.ToString(), trainBack.Id.ToString());
            var shinkansen = b.Transport("Shinkansen to Kyoto", Exact(4, "08:30", 4, "10:45"), "train", tokyoStation, kyotoStation);
            b.Stay("Ryokan in Gion", ryokan, Zoned(4, "15:00"), Zoned(7, "11:00"));
            b.Item("Fushimi Inari gates", OnDay("day_part", 4, "afternoon"), "sightseeing", inari);
            b.Item("Kaiseki dinner", Exact(4, "19:00", 4, "21:00"), "food", ryokan);
            b.Item("Arashiyama bamboo grove", OnDay("day_part", 5, "morning"), "nature", bamboo);
            b.Item("Lunch at Nishiki Market", new JsonObject { ["precision"] = "approximate", ["start"] = Zoned(5, "12:30"), ["end"] = Zoned(5, "13:30") }, "food", nishiki);
            var tea = b.Item("Tea ceremony", Exact(5, "15:00", 5, "16:00"), "culture", ryokan);
            tea.Data["participants"] = new JsonObject { ["inherit"] = false, ["values"] = new JsonArray(sam.Id.ToString()) };
            b.Item("Nara deer park", OnDay("all_day", 6), "nature", nara);
            var homebound = b.Transport("Flight home", Exact(7, "11:15", 7, "17:05", "Asia/Tokyo", "Europe/Berlin"), "flight", kix, fra);
            b.Item("Onsen evening?", null, "free_time");
            foreach (var item in b.Items) item.Data["participants"] ??= new JsonObject { ["inherit"] = false, ["values"] = new JsonArray(alex.Id.ToString(), sam.Id.ToString()) };
            ids = new SpringIds(outbound.Id, homebound.Id, shinkansen.Id, falls.Id, tea.Id, gracery.Id, sam.Id);
            return Task.CompletedTask;
        }, cancellation);
        return (git, ids);
    }

    /// <summary>The ids the tests look at in the sample trip.</summary>
    public sealed record SpringIds(Guid Outbound, Guid Homebound, Guid Shinkansen, Guid KegonFalls, Guid Tea, Guid Gracery, Guid Sam);

    /// <summary>"Autumn in Hamburg": a weekend across the end of summer time, with a night walk in the repeated hour.</summary>
    public static Task<GitRepository> AutumnInHamburgAsync(string folder, CancellationToken cancellation = default)
    {
        var manifest = Entity.CreateTrip("Autumn in Hamburg", "en", "Europe/Berlin");
        return CreateAsync(folder, manifest, b =>
        {
            var berlin = b.Place("Berlin Hauptbahnhof", 52.5251, 13.3694, "Europe/Berlin");
            var hamburg = b.Place("Hamburg Hauptbahnhof", 53.5530, 10.0069, "Europe/Berlin");
            var speicherstadt = b.Place("Speicherstadt", 53.5437, 9.9929, "Europe/Berlin");
            var hotel = b.Place("Hotel at the Alster", 53.5584, 10.0050, "Europe/Berlin");
            JsonObject Zoned(string local, string? offset = null) => new ZonedTime(local, "Europe/Berlin", offset).ToJson();
            b.Transport("Train to Hamburg", new JsonObject { ["precision"] = "exact", ["start"] = Zoned("2027-10-29T16:30:00"), ["end"] = Zoned("2027-10-29T18:15:00") }, "train", berlin, hamburg);
            b.Stay("Hotel at the Alster", hotel, Zoned("2027-10-29T19:00:00"), Zoned("2027-10-31T11:00:00"));
            // 02:30 happens twice on 31 October 2027; this is the second time, after the clocks went back.
            b.Item("Speicherstadt by night", new JsonObject { ["precision"] = "exact", ["start"] = Zoned("2027-10-31T02:30:00", "+01"), ["end"] = Zoned("2027-10-31T03:30:00") }, "sightseeing", speicherstadt);
            b.Transport("Train back to Berlin", new JsonObject { ["precision"] = "exact", ["start"] = Zoned("2027-10-31T15:00:00"), ["end"] = Zoned("2027-10-31T16:50:00") }, "train", hamburg, berlin);
            return Task.CompletedTask;
        }, cancellation);
    }

    /// <summary>"Summer in New Zealand": the ferry from Picton to Wellington, then a flight across the date line to Vancouver.</summary>
    public static Task<GitRepository> SummerInNewZealandAsync(string folder, CancellationToken cancellation = default)
    {
        var manifest = Entity.CreateTrip("Summer in New Zealand", "en", "Pacific/Auckland");
        return CreateAsync(folder, manifest, b =>
        {
            const string nz = "Pacific/Auckland";
            var picton = b.Place("Picton Ferry Terminal", -41.2906, 174.0010, nz);
            var wellington = b.Place("Wellington Ferry Terminal", -41.2730, 174.7840, nz);
            var auckland = b.Place("Auckland Airport", -37.0082, 174.7850, nz);
            var vancouver = b.Place("Vancouver International Airport", 49.1967, -123.1815, "America/Vancouver");
            JsonObject Exact(string from, string fromZone, string to, string toZone) =>
                new() { ["precision"] = "exact", ["start"] = new ZonedTime(from, fromZone).ToJson(), ["end"] = new ZonedTime(to, toZone).ToJson() };
            var ferry = b.Transport("Ferry to Wellington", Exact("2028-01-18T09:00:00", nz, "2028-01-18T12:30:00", nz), "ferry", picton, wellington);
            b.Attach(ferry, "ferry-ticket.png", "image/png", TicketPng);
            b.Transport("Flight to Auckland", Exact("2028-01-19T10:00:00", nz, "2028-01-19T11:05:00", nz), "flight", wellington, auckland);
            // Leaves in the evening of the 20th and lands on the morning of the same date, across the date line.
            b.Transport("Flight to Vancouver", Exact("2028-01-20T19:30:00", nz, "2028-01-20T11:30:00", "America/Vancouver"), "flight", auckland, vancouver);
            return Task.CompletedTask;
        }, cancellation);
    }

    /// <summary>Collects the entities and files of a trip being built.</summary>
    public sealed class Builder
    {
        private readonly List<EntityEdit> _edits = [];
        private readonly List<ResourceEdit> _resources = [];

        /// <summary>The entities so far.</summary>
        public IReadOnlyList<EntityEdit> Edits => _edits;

        /// <summary>The files so far.</summary>
        public IReadOnlyList<ResourceEdit> Resources => _resources;

        /// <summary>The schedule items so far.</summary>
        public IEnumerable<Entity> Items => _edits.Select(e => e.Value!).Where(e => e.Type == "schedule_item");

        private Entity Add(Entity entity)
        {
            _edits.Add(new EntityEdit(entity.Id, entity));
            return entity;
        }

        public Entity Person(string name) => Add(Entity.Create("person", name));

        public Entity Place(string name, double latitude, double longitude, string zone = "Asia/Tokyo")
        {
            var place = Add(Entity.Create("place", name));
            place.Data["location"] = new JsonObject { ["latitude"] = latitude, ["longitude"] = longitude };
            place.Data["timezone"] = zone;
            return place;
        }

        public Entity Item(string title, JsonObject? time, string? category = null, Entity? place = null)
        {
            var item = Add(Entity.Create("schedule_item", title));
            item.Data["status"] = "planned";
            item.Data["time"] = time;
            if (category is not null) item.Data["category"] = category;
            if (place is not null) item.Data["default_place"] = place.Id.ToString();
            return item;
        }

        public Entity Transport(string title, JsonObject time, string type, Entity from, Entity to)
        {
            var item = Item(title, time);
            item.Data["components"]!["transport"] = new JsonObject
            {
                ["type"] = type,
                ["departure"] = new JsonObject { ["place"] = from.Id.ToString() },
                ["arrival"] = new JsonObject { ["place"] = to.Id.ToString() },
            };
            return item;
        }

        public Entity Stay(string title, Entity place, JsonObject checkIn, JsonObject checkOut)
        {
            var item = Item(title, new JsonObject { ["precision"] = "exact", ["start"] = checkIn.DeepClone(), ["end"] = checkOut.DeepClone() });
            item.Data["components"]!["accommodation"] = new JsonObject { ["place"] = place.Id.ToString(), ["check_in"] = checkIn, ["check_out"] = checkOut };
            return item;
        }

        public Entity Attach(Entity owner, string name, string mediaType, byte[] bytes)
        {
            var (document, resource) = TravelRepository.PrepareDocument(bytes, name, mediaType);
            Add(document);
            _resources.Add(resource);
            var content = owner.Data["content"] as JsonArray ?? [];
            content.Add(TripCommands.ContentEntry(document));
            owner.Data["content"] = content;
            return document;
        }
    }
}
