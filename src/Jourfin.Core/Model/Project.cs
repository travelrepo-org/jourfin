using NodaTime;

namespace Jourfin.Core.Model;

/// <summary>
/// A Jourfin project: everything one <c>.jourfin</c> file holds. The project is canonical; caches,
/// thumbnails and settings outside it can be rebuilt. It is immutable; every change goes through a command,
/// which produces a new project.
/// </summary>
public sealed record Project : IEntity
{
    /// <summary>The project's id, also in the manifest.</summary>
    public required Id<Project> Id { get; init; }

    /// <summary>The project's name, as the start screen and the window title show it.</summary>
    public required string Title { get; init; }

    /// <summary>The language of the texts the user writes (BCP 47). Trip content is never translated.</summary>
    public string Language { get; init; } = "en";

    /// <summary>Whether originals are stored in the file or stay at their source. Chosen when the project is created.</summary>
    public required StorageMode Mode { get; init; }

    /// <summary>Manifest data: format version, creating app, times and required features.</summary>
    public required Manifest Manifest { get; init; }

    /// <summary>Linked trips; none, one or several.</summary>
    public ValueList<TripLink> Trips { get; init; } = [];

    /// <summary>The snapshots of the linked trips, one per link with the link's id (PROJECT_FORMAT §3.4).</summary>
    public ValueList<TripSnapshot> TripSnapshots { get; init; } = [];

    /// <summary>Media sources, always including the implicit "Added files" source.</summary>
    public ValueList<MediaSource> Sources { get; init; } = [];

    /// <summary>The library: every media item imported into the project, used on pages or not.</summary>
    public ValueList<MediaItem> Library { get; init; } = [];

    /// <summary>Unknown fields of the library document itself (<c>media.yaml</c>), kept for the next save.</summary>
    public Extensions LibraryExtensions { get; init; } = Extensions.Empty;

    /// <summary>GPS tracks.</summary>
    public ValueList<Track> Tracks { get; init; } = [];

    /// <summary>The imported recordings, unchanged (TRACKS.md §2; PROJECT_FORMAT §3.3).</summary>
    public ValueList<Recording> Recordings { get; init; } = [];

    /// <summary>
    /// Keys of suggested tracks someone deleted (<see cref="TrackSource.Key"/>): updates and imports do not bring
    /// them back (TRACKS.md §2.4).
    /// </summary>
    public ValueList<string> DeclinedTracks { get; init; } = [];

    /// <summary>Clock offsets per camera or device.</summary>
    public ValueList<ClockOffset> Clocks { get; init; } = [];

    /// <summary>
    /// The templates the project's productions use, copied into the file so it renders the same anywhere
    /// (PROJECT_FORMAT §5, TEMPLATES.md §9); a project's copy wins over a newer built-in one until "Update template".
    /// </summary>
    public ValueList<EmbeddedTemplate> Templates { get; init; } = [];

    /// <summary>The plan: chapters with their chosen and suggested media.</summary>
    public Storyboard Storyboard { get; init; } = Storyboard.Empty;

    /// <summary>Photo books, slideshows, videos and calendars, each with its own pages.</summary>
    public ValueList<Production> Productions { get; init; } = [];

    /// <summary>Themes the productions use.</summary>
    public ValueList<Theme> Themes { get; init; } = [];

    /// <summary>Font files that travel with the project. System fonts are never among them.</summary>
    public ValueList<FontFile> Fonts { get; init; } = [];

    /// <summary>What exports leave out or blur.</summary>
    public PrivacySettings Privacy { get; init; } = PrivacySettings.Default;

    /// <inheritdoc />
    public Extensions Extensions { get; init; } = Extensions.Empty;

    /// <inheritdoc />
    Guid IEntity.Key => Id.Value;

    /// <summary>
    /// A new, empty project with the implicit "Added files" source.
    /// </summary>
    /// <param name="id">The project's id.</param>
    /// <param name="title">Its name.</param>
    /// <param name="mode">The storage mode the user chose.</param>
    /// <param name="created">When it was created.</param>
    /// <param name="createdWith">The creating application and version, such as <c>Jourfin 0.1.0</c>.</param>
    /// <param name="addedSource">The id of the "Added files" source.</param>
    public static Project Create(Id<Project> id, string title, StorageMode mode, Instant created, string createdWith, Id<MediaSource> addedSource) => new()
    {
        Id = id,
        Title = title,
        Mode = mode,
        Manifest = new Manifest { Format = Manifest.CurrentFormat, CreatedWith = createdWith, Created = created, Modified = created },
        Sources = [MediaSource.Added(addedSource)],
    };
}

/// <summary>How a project stores the originals of its media.</summary>
public enum StorageMode
{
    /// <summary>Originals of the library are stored in the file. Large; exports anywhere.</summary>
    Portable,

    /// <summary>Originals stay at their source; the file holds proxies. Small; full-quality exports need the sources.</summary>
    Linked,
}

/// <summary>The manifest's own data (<c>jourfin.yaml</c>).</summary>
public sealed record Manifest
{
    /// <summary>The format this version writes.</summary>
    public const string CurrentFormat = "jourfin/1.1";

    /// <summary>The format and version, such as <c>jourfin/1.0</c>.</summary>
    public required string Format { get; init; }

    /// <summary>The application that created the file, such as <c>Jourfin 0.1.0</c>.</summary>
    public required string CreatedWith { get; init; }

    /// <summary>When the project was created.</summary>
    public required Instant Created { get; init; }

    /// <summary>When it was last saved.</summary>
    public required Instant Modified { get; init; }

    /// <summary>Capabilities a reader must know to show the file fully; a reader without one opens it read-only.</summary>
    public ValueList<string> Features { get; init; } = [];

    /// <summary>Unknown manifest fields and its extension namespaces.</summary>
    public Extensions Extensions { get; init; } = Extensions.Empty;
}

/// <summary>Export options that protect places and positions.</summary>
/// <param name="HidePlaces">Trip places that are never drawn on maps or written into exports, such as home.</param>
/// <param name="RoundCoordinatesToMetres">Coordinates in exports are rounded to this many metres; 0 keeps them exact.</param>
public sealed record PrivacySettings(ValueList<Guid> HidePlaces, int RoundCoordinatesToMetres)
{
    /// <summary>Nothing hidden, exact coordinates.</summary>
    public static PrivacySettings Default { get; } = new([], 0);
}

/// <summary>A template package copied into a project: its id and text files (TEMPLATES.md §1).</summary>
/// <param name="Id">The template id, such as <c>jourfin.pages.two-photos</c>.</param>
/// <param name="Files">Its files by path inside the package, <c>template.yaml</c> first; template packages hold text only (YAML, SVG, Markdown).</param>
public sealed partial record EmbeddedTemplate(string Id, ValueList<TemplateFile> Files)
{
    /// <summary>The manifest's text.</summary>
    public string Manifest => Files.FirstOrDefault(f => f.Path == "template.yaml")?.Text ?? "";

    /// <summary>The version its manifest states, or 0 when it states none Jourfin reads (another tool's package).</summary>
    public int Version => VersionLine().Match(Manifest) is { Success: true } m && int.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;

    [System.Text.RegularExpressions.GeneratedRegex(@"^version:\s*([0-9]+)\s*(#.*)?$", System.Text.RegularExpressions.RegexOptions.Multiline)]
    private static partial System.Text.RegularExpressions.Regex VersionLine();
}

/// <summary>One file of a template package.</summary>
/// <param name="Path">Its path inside the package, with forward slashes.</param>
/// <param name="Text">Its text.</param>
public sealed record TemplateFile(string Path, string Text);
