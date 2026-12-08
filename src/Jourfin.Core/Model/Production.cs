using System.Text.Json.Serialization;
using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>
/// What the user makes, by its stable id. The interface calls a production by its kind (photo book,
/// slideshow, video, calendar); a kind brings presets, templates and element types, and output formats
/// render it. New kinds need no Core change.
/// </summary>
/// <param name="Value">The id, such as <c>photobook</c>.</param>
public readonly record struct ProductionKind(string Value)
{
    /// <summary>A printed photo book.</summary>
    public static ProductionKind PhotoBook { get; } = new("photobook");

    /// <summary>A slideshow.</summary>
    public static ProductionKind Slideshow { get; } = new("slideshow");

    /// <summary>A video.</summary>
    public static ProductionKind Video { get; } = new("video");

    /// <summary>A photo calendar.</summary>
    public static ProductionKind Calendar { get; } = new("calendar");

    /// <summary>Whether pages of this kind have a duration.</summary>
    public bool IsTimed => this == Slideshow || this == Video;

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>
/// A photo book, slideshow, video or calendar: pages built from the library, the trip and the storyboard.
/// It references library media by id and never owns them.
/// </summary>
public sealed record Production : IEntity
{
    /// <summary>The production's id.</summary>
    public required Id<Production> Id { get; init; }

    /// <summary>Its kind.</summary>
    public required ProductionKind Kind { get; init; }

    /// <summary>Its name in Produce; several productions may share a kind.</summary>
    public required string Title { get; init; }

    /// <summary>The preset template it started from, such as <c>jourfin.presets.a4-landscape</c>.</summary>
    public string? Preset { get; init; }

    /// <summary>The theme it uses.</summary>
    public Id<Theme>? Theme { get; init; }

    /// <summary>The unit of its page sizes and frames.</summary>
    public required PageUnit Unit { get; init; }

    /// <summary>The page size.</summary>
    public required Size PageSize { get; init; }

    /// <summary>Bleed around each page, in millimetres, for print.</summary>
    public double? BleedMm { get; init; }

    /// <summary>Calendar settings, for calendars.</summary>
    public CalendarSettings? Calendar { get; init; }

    /// <summary>The pages, slides or scenes, in order.</summary>
    public ValueList<Page> Pages { get; init; } = [];

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>The settings of a calendar production.</summary>
/// <param name="Start">The first month.</param>
/// <param name="Months">How many months.</param>
/// <param name="Layout">Month or week pages.</param>
/// <param name="WeekStart">The first day of a week.</param>
/// <param name="Locale">The language of month and weekday names.</param>
public sealed record CalendarSettings(YearMonth Start, int Months, CalendarLayout Layout, IsoDayOfWeek WeekStart, string Locale)
{
    /// <summary>Whether the grid shows ISO week numbers.</summary>
    public bool WeekNumbers { get; init; }

    /// <summary>Fields of the calendar block this version does not know, kept as they were.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <summary>The months it covers, in order.</summary>
    public IEnumerable<YearMonth> AllMonths => Enumerable.Range(0, Months).Select(i => Start.OnDayOfMonth(1).PlusMonths(i).ToYearMonth());
}

/// <summary>How a calendar is paged.</summary>
public enum CalendarLayout
{
    /// <summary>One page per month.</summary>
    Month,

    /// <summary>One page per week.</summary>
    Week,
}

/// <summary>A page, slide or scene of a production.</summary>
public sealed record Page : IEntity
{
    /// <summary>The page's id.</summary>
    public required Id<Page> Id { get; init; }

    /// <summary>The chapter it belongs to, if any.</summary>
    public Id<Chapter>? Chapter { get; init; }

    /// <summary>The template it was laid out with, such as <c>jourfin.pages.two-photos-map</c>.</summary>
    public string? Template { get; init; }

    /// <summary>The template's parameters as set for this page; their meaning belongs to the template.</summary>
    public ValueList<UnknownField> TemplateParams { get; init; } = [];

    /// <summary>How long it shows, for slideshows and videos.</summary>
    public Duration? Duration { get; init; }

    /// <summary>The transition into this page, for slideshows and videos.</summary>
    public Transition? Transition { get; init; }

    /// <summary>Whether the user changed the layout; rebuilds keep such pages.</summary>
    public bool Edited { get; init; }

    /// <summary>The month the page shows, for calendars.</summary>
    public YearMonth? Month { get; init; }

    /// <summary>The first day of the week the page shows, for calendars with week pages.</summary>
    public LocalDate? Week { get; init; }

    /// <summary>The elements, from back to front.</summary>
    public ValueList<Element> Elements { get; init; } = [];

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>A transition between pages.</summary>
/// <param name="Kind">The transition's id, such as <c>dissolve</c>.</param>
/// <param name="Duration">How long it takes.</param>
public sealed record Transition(string Kind, Duration Duration);

/// <summary>
/// Something on a page. Geometry is absolute in the production's unit; the template slot it came from is
/// kept so the template can be applied again. Element kinds are a closed set in 0.1; new kinds come with the
/// template language. Photo and video elements share <see cref="MediaElement"/>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PhotoElement), "photo")]
[JsonDerivedType(typeof(VideoElement), "video")]
[JsonDerivedType(typeof(TextElement), "text")]
[JsonDerivedType(typeof(MapElement), "map")]
[JsonDerivedType(typeof(ShapeElement), "shape")]
[JsonDerivedType(typeof(CalendarGridElement), "calendar_grid")]
[JsonDerivedType(typeof(ElevationProfileElement), "elevation_profile")]
[JsonDerivedType(typeof(UnknownElement), "unknown")]
public abstract record Element : IEntity
{
    /// <summary>The element's id.</summary>
    public required Id<Element> Id { get; init; }

    /// <summary>The template slot it fills, if any.</summary>
    public string? Slot { get; init; }

    /// <summary>Where it is on the page.</summary>
    public required Rect Frame { get; init; }

    /// <summary>The group it belongs to on its page: elements of one group are selected and moved together. Null for none.</summary>
    public Guid? Group { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>
/// Something from the library in a frame: what photo and video elements share. A video or motion photo shows
/// a still; a 360° item shows a view of it.
/// </summary>
public abstract record MediaElement : Element
{
    /// <summary>The library item shown; null for an empty slot.</summary>
    public Id<MediaItem>? Media { get; init; }

    /// <summary>Rotation, mirroring, zoom and perspective.</summary>
    public PhotoTransform Transform { get; init; } = PhotoTransform.None;

    /// <summary>The part of the source shown, as fractions of its width and height.</summary>
    public Rect Crop { get; init; } = new(0, 0, 1, 1);

    /// <summary>The mask's id, such as <c>rounded</c> or <c>ellipse</c>; null for a plain rectangle.</summary>
    public string? Mask { get; init; }

    /// <summary>The corner radius of a rounded mask, in the production's unit.</summary>
    public double CornerRadius { get; init; }

    /// <summary>
    /// For a video or motion photo: the time of the frame shown where nothing plays (books, calendars, PDFs,
    /// thumbnails). Null means the default: the photo of a motion photo, a third into a video.
    /// </summary>
    public Duration? Still { get; init; }

    /// <summary>For a 360° item: how it is projected into the frame. Null shows its initial flat view.</summary>
    public SphericalView? View { get; init; }

    /// <summary>The caption, usually a binding such as <c>{{media.caption}}</c>.</summary>
    public string? Caption { get; init; }

    /// <summary>The description for people who cannot see it, usually <c>{{media.alt}}</c>.</summary>
    public string? Alt { get; init; }
}

/// <summary>A still picture: a photo, a frame of a video or motion photo, or a view of a 360° item.</summary>
public sealed record PhotoElement : MediaElement;

/// <summary>
/// A clip from a video or the clip of a motion photo, for slideshows and videos. Where nothing plays it
/// shows its <see cref="MediaElement.Still"/>.
/// </summary>
public sealed record VideoElement : MediaElement
{
    /// <summary>The part of the source that plays.</summary>
    public required ClipRange Clip { get; init; }

    /// <summary>Loudness from 0 (muted, the default) to 1 (as recorded).</summary>
    public double Volume { get; init; }

    /// <summary>Playback speed, from 0.25 to 4.</summary>
    public double Speed { get; init; } = 1;
}

/// <summary>Start and end within a source clip.</summary>
/// <param name="From">The start.</param>
/// <param name="To">The end; after <paramref name="From"/>.</param>
public sealed record ClipRange(Duration From, Duration To);

/// <summary>How a 360° picture appears in a frame.</summary>
public enum ViewMode
{
    /// <summary>What a normal camera would see in one direction.</summary>
    Flat,

    /// <summary>The whole circle as a wide strip.</summary>
    Panorama,

    /// <summary>The stereographic "little planet".</summary>
    Planet,
}

/// <summary>
/// The view of a 360° item. Flat uses all angles and the field of view; the panorama strip uses yaw as its
/// starting heading, pitch as the horizon's height and the field of view as the vertical band; the little
/// planet uses roll as its rotation and the field of view as its zoom (a negative pitch looks up for a
/// "tunnel").
/// </summary>
/// <param name="Mode">Flat, panorama strip or little planet.</param>
/// <param name="Angles">Where it looks.</param>
/// <param name="FieldOfView">Degrees.</param>
/// <param name="Keyframes">For slideshows and videos: how the view moves over the page's time; empty when it stands still.</param>
public sealed record SphericalView(ViewMode Mode, ViewAngles Angles, double FieldOfView, ValueList<ViewKeyframe> Keyframes);

/// <summary>A view at a moment of the page's time.</summary>
/// <param name="At">The moment, as a fraction of the page's time from 0 to 1.</param>
/// <param name="Angles">Where it looks.</param>
/// <param name="FieldOfView">Degrees.</param>
/// <param name="Easing">The easing towards this keyframe, such as <c>ease-in-out</c>; null for linear.</param>
public sealed record ViewKeyframe(double At, ViewAngles Angles, double FieldOfView, string? Easing = null);

/// <summary>How a photo is turned, mirrored, zoomed and tilted.</summary>
/// <param name="Rotate">Degrees clockwise.</param>
/// <param name="MirrorX">Whether it is mirrored left to right.</param>
/// <param name="Scale">Zoom; 1 fills the frame.</param>
/// <param name="Perspective">A perspective tilt, or null.</param>
public sealed record PhotoTransform(double Rotate, bool MirrorX, double Scale, Transform3? Perspective)
{
    /// <summary>Upright, unmirrored, unzoomed.</summary>
    public static PhotoTransform None { get; } = new(0, false, 1, null);
}

/// <summary>Text, which may contain bindings such as <c>{{chapter.title}}</c>.</summary>
public sealed record TextElement : Element
{
    /// <summary>The text with its bindings.</summary>
    public required string Text { get; init; }

    /// <summary>The text resolved and frozen by "Detach from trip"; null while it follows its bindings.</summary>
    public string? ResolvedText { get; init; }

    /// <summary>Font, weight, size and colour.</summary>
    public required TextStyle Style { get; init; }

    /// <summary>Alignment in the frame.</summary>
    public TextAlign Align { get; init; } = TextAlign.StartTop;
}

/// <summary>How text looks.</summary>
/// <param name="Font">The font family.</param>
/// <param name="Weight">The weight, 100 to 900.</param>
/// <param name="SizePt">The size in points.</param>
/// <param name="Color">A theme token such as <c>@text</c>, or a hex colour.</param>
public sealed record TextStyle(string Font, int Weight, double SizePt, string Color);

/// <summary>Where text sits in its frame.</summary>
/// <param name="Horizontal">Horizontal alignment.</param>
/// <param name="Vertical">Vertical alignment.</param>
public sealed record TextAlign(Alignment Horizontal, Alignment Vertical)
{
    /// <summary>At the start of the line, at the top.</summary>
    public static TextAlign StartTop { get; } = new(Alignment.Start, Alignment.Start);
}

/// <summary>An alignment along one axis.</summary>
public enum Alignment
{
    /// <summary>Left (or right in right-to-left text) or top.</summary>
    Start,

    /// <summary>Centred.</summary>
    Center,

    /// <summary>Right or bottom.</summary>
    End,
}

/// <summary>A map.</summary>
public sealed record MapElement : Element
{
    /// <summary>The map style's id, such as <c>jourfin.maps.outline</c>.</summary>
    public required string Style { get; init; }

    /// <summary>
    /// Styles only the editors may use, such as the online background with OpenStreetMap tiles: never in a page's map,
    /// never in an output (GEO.md §8).
    /// </summary>
    public static IReadOnlySet<string> EditorOnlyStyles { get; } = new HashSet<string>(["jourfin.maps.editing"], StringComparer.Ordinal);

    /// <summary>The part of the globe shown.</summary>
    public MapRegion Region { get; init; } = MapRegion.Fit;

    /// <summary>The layers drawn, in order, such as <c>land</c>, <c>track</c> or <c>attribution</c>.</summary>
    public ValueList<string> Layers { get; init; } = [];

    /// <summary>The tracks it draws; empty draws the page's chapter's tracks (TRACKS.md §5.1).</summary>
    public ValueList<Id<Track>> Tracks { get; init; } = [];

    /// <summary>How the map is looked at: from the top (null), or tilted with the track lifted (TRACKS.md §5.3).</summary>
    public MapPerspective? View { get; init; }
}

/// <summary>How a map is looked at (TRACKS.md §5.3).</summary>
public enum MapViewMode
{
    /// <summary>Straight down, the default.</summary>
    Top,

    /// <summary>A tilted plane with the track lifted by its elevation.</summary>
    Tilted,
}

/// <summary>
/// A tilted map's fixed camera (T10): which way it looks, how far it tilts, what it frames and how much the track's
/// elevation is exaggerated, with a curtain down to the ground. Unknown fields, such as the keyframes slideshows and
/// videos add later, stay in <see cref="Extensions"/>.
/// </summary>
/// <param name="Mode">Top or tilted.</param>
/// <param name="Bearing">Degrees, the direction the camera looks (0 north).</param>
/// <param name="Pitch">Degrees from straight down, 0 to 75.</param>
/// <param name="FitTrack">Frame the track (true) or the region (false).</param>
/// <param name="Lift">Elevation exaggeration; 0 lays the track flat.</param>
/// <param name="Curtain">Whether a translucent band goes down from the track to the ground.</param>
public sealed record MapPerspective(MapViewMode Mode, double Bearing = 0, double Pitch = 55, bool FitTrack = true, double Lift = 3, bool Curtain = true)
{
    /// <summary>Fields this version does not know, kept as they were.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <summary>The largest pitch: steeper shows mostly sky.</summary>
    public const double MaxPitch = 75;
}

/// <summary>A shape, such as a coloured band behind text.</summary>
public sealed record ShapeElement : Element
{
    /// <summary>The shape's id, such as <c>rect</c> or <c>ellipse</c>.</summary>
    public required string Shape { get; init; }

    /// <summary>A theme token or hex colour, or null for no fill.</summary>
    public string? Fill { get; init; }

    /// <summary>A theme token or hex colour for the outline, or null for none.</summary>
    public string? Stroke { get; init; }
}

/// <summary>The grid of days of a calendar month or week.</summary>
public sealed record CalendarGridElement : Element
{
    /// <summary>The month, usually the binding <c>{{page.month}}</c>.</summary>
    public required string Month { get; init; }

    /// <summary>Days with a note.</summary>
    public ValueList<CalendarMark> Marks { get; init; } = [];
}

/// <summary>
/// An element of a kind this version does not know, such as one a newer Jourfin added. Everything but its
/// id, slot and frame is in <see cref="Element.Extensions"/>; it is kept, moved and saved as it is, and not
/// drawn.
/// </summary>
public sealed record UnknownElement : Element
{
    /// <summary>The element type as written in the file.</summary>
    public required string Kind { get; init; }
}

/// <summary>A note on a calendar day.</summary>
/// <param name="Date">The day.</param>
/// <param name="Text">The note.</param>
public sealed record CalendarMark(LocalDate Date, string Text);

/// <summary>
/// An elevation profile of tracks (TRACKS.md §5.2): height over distance or over time, pauses kept or trimmed, with
/// markers and labels. Without heights it draws nothing invented and says so.
/// </summary>
public sealed record ElevationProfileElement : Element
{
    /// <summary>The tracks it shows, one after another; empty shows the page's chapter's tracks.</summary>
    public ValueList<Id<Track>> Tracks { get; init; } = [];

    /// <summary>What runs along: <c>distance</c> or <c>time</c>.</summary>
    public string X { get; init; } = "distance";

    /// <summary>With time along: <c>keep</c> or <c>trim</c> the pauses.</summary>
    public string Pauses { get; init; } = "trim";

    /// <summary>The lowest height shown in metres, or null to fit the track.</summary>
    public double? YFrom { get; init; }

    /// <summary>The highest height shown in metres, or null to fit the track.</summary>
    public double? YTo { get; init; }

    /// <summary>
    /// With a fitted range: the range is at least 200 m divided by this, so a flat walk stays flat and 2 makes small
    /// climbs twice as tall.
    /// </summary>
    public double Exaggeration { get; init; } = 1;

    /// <summary>Units: <c>metric</c> or <c>imperial</c>.</summary>
    public string Units { get; init; } = "metric";

    /// <summary>The area's colour or token.</summary>
    public string? Fill { get; init; }

    /// <summary>The line's colour or token.</summary>
    public string? Stroke { get; init; }

    /// <summary>The line's width in points.</summary>
    public double WidthPt { get; init; } = 1.4;

    /// <summary>Markers: <c>highest</c>, <c>photos</c>, <c>pauses</c>.</summary>
    public ValueList<string> Markers { get; init; } = [];

    /// <summary>Labels: <c>start</c>, <c>end</c>, <c>highest</c>.</summary>
    public ValueList<string> Labels { get; init; } = [];
}

/// <summary>A theme: colours, fonts and spacing for a production. Its contents come with the template language.</summary>
public sealed record Theme : IEntity
{
    /// <summary>The theme's id.</summary>
    public required Id<Theme> Id { get; init; }

    /// <summary>Its name.</summary>
    public required string Name { get; init; }

    /// <summary>The theme template it comes from, if any.</summary>
    public string? Template { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>A font file that travels with the project.</summary>
public sealed record FontFile : IEntity
{
    /// <summary>The font's id.</summary>
    public required Id<FontFile> Id { get; init; }

    /// <summary>The family, such as <c>Plus Jakarta Sans</c>.</summary>
    public required string Family { get; init; }

    /// <summary>The style, such as <c>SemiBold Italic</c>.</summary>
    public required string Style { get; init; }

    /// <summary>The licence as the file declares it.</summary>
    public string? License { get; init; }

    /// <summary>Who added it.</summary>
    public required FontOrigin Origin { get; init; }

    /// <summary>The file's bytes in the asset store.</summary>
    public required ContentHash File { get; init; }

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;
}

/// <summary>Where a bundled font came from. System fonts are never bundled.</summary>
public enum FontOrigin
{
    /// <summary>The user added the file.</summary>
    User,

    /// <summary>A template ships it.</summary>
    Template,
}
