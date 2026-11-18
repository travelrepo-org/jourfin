using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>The plan: chapters in the user's order. Productions are built from it.</summary>
/// <param name="Chapters">The chapters, in order.</param>
public sealed record Storyboard(ValueList<Chapter> Chapters)
{
    /// <summary>No chapters.</summary>
    public static Storyboard Empty { get; } = new([]);

    /// <summary>Unknown fields and extension namespaces of the storyboard document.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;
}

/// <summary>
/// A chapter of the story: a day, a place or a group the user named. Title, span, chosen media and map
/// region may be proposed by Jourfin and overridden; an override survives every rebuild.
/// </summary>
public sealed record Chapter : IEntity
{
    /// <summary>The chapter's id.</summary>
    public required Id<Chapter> Id { get; init; }

    /// <summary>The title.</summary>
    public required Suggested<string> Title { get; init; }

    /// <summary>What part of the trip it covers. Empty for a chapter that is just a named group.</summary>
    public Suggested<ChapterSpan> Span { get; init; } = new(ChapterSpan.None);

    /// <summary>The media chosen for it, in order.</summary>
    public Suggested<ValueList<Id<MediaItem>>> Media { get; init; } = new([]);

    /// <summary>Further media Jourfin suggests and nobody chose yet.</summary>
    public ValueList<Id<MediaItem>> Candidates { get; init; } = [];

    /// <summary>The map region for the chapter's maps.</summary>
    public Suggested<MapRegion> Region { get; init; } = new(MapRegion.Fit);

    /// <summary>The user's notes.</summary>
    public string Notes { get; init; } = "";

    /// <summary>The trip it was derived from, if any.</summary>
    public Id<TripLink>? Trip { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>The part of a trip a chapter covers: trip days, a time range, both or neither.</summary>
/// <param name="Days">Trip days.</param>
/// <param name="From">Start, for chapters from clustering.</param>
/// <param name="To">End, for chapters from clustering.</param>
public sealed record ChapterSpan(ValueList<LocalDate> Days, Instant? From = null, Instant? To = null)
{
    /// <summary>No days and no times: a group in the user's order.</summary>
    public static ChapterSpan None { get; } = new([]);
}

/// <summary>Bounds on the globe.</summary>
/// <param name="South">Southern latitude.</param>
/// <param name="West">Western longitude; greater than <paramref name="East"/> across the date line.</param>
/// <param name="North">Northern latitude.</param>
/// <param name="East">Eastern longitude.</param>
public readonly record struct GeoBounds(double South, double West, double North, double East);

/// <summary>Which part of the globe a map shows.</summary>
/// <param name="Auto">Whether it fits around the content.</param>
/// <param name="Padding">Space around the content, as a fraction of the map's size.</param>
/// <param name="Bounds">Fixed bounds when not automatic.</param>
public sealed record MapRegion(bool Auto, double Padding, GeoBounds? Bounds)
{
    /// <summary>Fit around the content with a tenth of space around it.</summary>
    public static MapRegion Fit { get; } = new(true, 0.1, null);
}
