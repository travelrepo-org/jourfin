using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>A person of a linked trip.</summary>
/// <param name="Id">The person's id in the trip.</param>
/// <param name="Name">The display name.</param>
public sealed record TripPerson(Guid Id, string Name);

/// <summary>A place of a linked trip.</summary>
/// <param name="Id">The place's id in the trip.</param>
/// <param name="Name">Its name.</param>
/// <param name="LocalName">Its name in the local language, when the trip has one.</param>
/// <param name="Latitude">Latitude, when known.</param>
/// <param name="Longitude">Longitude, when known.</param>
/// <param name="Zone">Its time zone, when known.</param>
public sealed record TripPlace(Guid Id, string Name, string? LocalName, double? Latitude, double? Longitude, string? Zone);

/// <summary>A file attached to a schedule item, such as a GPX of the hike (TRACKS.md §2.4) or a ticket.</summary>
/// <param name="Path">Its path in the trip repository.</param>
/// <param name="Name">Its name in the trip, such as <c>kegon-falls.gpx</c>.</param>
/// <param name="MediaType">Its media type.</param>
/// <param name="Hash">The hash of its bytes.</param>
/// <param name="Length">Its size in bytes.</param>
public sealed record TripFile(string Path, string Name, string MediaType, ContentHash Hash, long Length);

/// <summary>
/// A schedule item of a linked trip, as Jourfin uses it: when it is (an exact span, or only a day), where, with
/// whom, and what is attached. Times are instants; <see cref="Zone"/> is the zone they are shown in.
/// </summary>
/// <param name="Id">The item's id in the trip.</param>
/// <param name="Title">Its title.</param>
/// <param name="Kind">What it is: activity, transport, accommodation, food, sightseeing, culture, nature, … (TravelRepo's classification).</param>
/// <param name="Category">The category written in the trip, when any.</param>
/// <param name="Precision">How exact its time is: exact, approximate, window, day_part, all_day, unscheduled.</param>
/// <param name="Start">The start, when placed.</param>
/// <param name="End">The end, when placed.</param>
/// <param name="Zone">The zone of its start.</param>
/// <param name="Date">The day, for items placed by day only.</param>
/// <param name="Place">Its place.</param>
/// <param name="People">Who takes part.</param>
/// <param name="Files">What is attached.</param>
/// <param name="Parent">The item it belongs to, such as a day trip.</param>
public sealed record TripItem(
    Guid Id, string Title, string Kind, string? Category, string Precision, Instant? Start, Instant? End, string? Zone, LocalDate? Date,
    Guid? Place, ValueList<Guid> People, ValueList<TripFile> Files, Guid? Parent);

/// <summary>A day of a linked trip with its items, in the trip's zone.</summary>
/// <param name="Date">The day.</param>
/// <param name="Items">The items starting that day, in time order.</param>
public sealed record TripDay(LocalDate Date, ValueList<TripItem> Items);

/// <summary>A journey with both ends: a flight, a train, a ferry (GEO.md §5, arcs and lines on maps).</summary>
/// <param name="Id">The schedule item's id.</param>
/// <param name="Kind">The transport type, such as flight, train or ferry.</param>
/// <param name="From">Where it starts.</param>
/// <param name="To">Where it ends.</param>
/// <param name="Start">Departure, when known.</param>
/// <param name="End">Arrival, when known.</param>
public sealed record TripLeg(Guid Id, string Kind, Guid From, Guid To, Instant? Start, Instant? End);

/// <summary>A stay: a place and its nights.</summary>
/// <param name="Id">The schedule item's id.</param>
/// <param name="Place">Where.</param>
/// <param name="Nights">The dates of the nights.</param>
public sealed record TripStay(Guid Id, Guid Place, ValueList<LocalDate> Nights);

/// <summary>
/// A reduced copy of a linked trip (PROJECT_FORMAT §3.4), so the project opens without the trip repository. Its
/// id is the id of the <see cref="TripLink"/>. Derived and refreshed from the trip, never edited.
/// </summary>
public sealed record TripSnapshot : IEntity
{
    /// <summary>The trip link's id.</summary>
    public required Id<TripLink> Id { get; init; }

    /// <summary>The trip's own id in TravelRepo.</summary>
    public Guid? Trip { get; init; }

    /// <summary>The trip's title.</summary>
    public required string Title { get; init; }

    /// <summary>The first day.</summary>
    public LocalDate? Start { get; init; }

    /// <summary>The last day.</summary>
    public LocalDate? End { get; init; }

    /// <summary>The trip's default time zone.</summary>
    public string? Zone { get; init; }

    /// <summary>The people.</summary>
    public ValueList<TripPerson> People { get; init; } = [];

    /// <summary>The places.</summary>
    public ValueList<TripPlace> Places { get; init; } = [];

    /// <summary>The days with their items.</summary>
    public ValueList<TripDay> Days { get; init; } = [];

    /// <summary>Items without a day.</summary>
    public ValueList<TripItem> Unscheduled { get; init; } = [];

    /// <summary>Journeys with both ends.</summary>
    public ValueList<TripLeg> Legs { get; init; } = [];

    /// <summary>Stays.</summary>
    public ValueList<TripStay> Stays { get; init; } = [];

    /// <summary>Unknown fields and extension namespaces.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;

    Guid IEntity.Key => Id.Value;

    /// <summary>Every item, scheduled or not.</summary>
    public IEnumerable<TripItem> Items => Days.SelectMany(d => d.Items).Concat(Unscheduled);
}
