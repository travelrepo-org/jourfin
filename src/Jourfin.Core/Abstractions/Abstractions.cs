using Jourfin.Core.Model;
using NodaTime;

namespace Jourfin.Core.Abstractions;

/// <summary>What an output format can carry.</summary>
[Flags]
public enum OutputCapabilities
{
    /// <summary>Nothing beyond pages.</summary>
    None = 0,

    /// <summary>Still pages, such as a PDF.</summary>
    StaticPages = 1,

    /// <summary>Durations and transitions.</summary>
    Time = 2,

    /// <summary>Sound.</summary>
    Audio = 4,

    /// <summary>Print features: bleed, crop marks, physical sizes.</summary>
    Print = 8,

    /// <summary>Interaction, such as clicking through a slideshow.</summary>
    Interactivity = 16,
}

/// <summary>Where an export goes.</summary>
/// <param name="Path">The file or folder to write.</param>
public sealed record OutputTarget(string Path);

/// <summary>How an export is made (OUTPUTS.md §1).</summary>
public sealed record OutputOptions
{
    /// <summary>The time written into the file (PDF creation date, MP4 metadata), so renders can be pinned; null for now.</summary>
    public Instant? Timestamp { get; init; }

    /// <summary>"Remove location metadata": no embedded picture carries GPS.</summary>
    public bool StripLocation { get; init; } = true;

    /// <summary>"Screen version": no bleed, smaller pictures, links work.</summary>
    public bool Screen { get; init; }

    /// <summary>Crop marks outside the bleed.</summary>
    public bool CropMarks { get; init; }

    /// <summary>The most pixels per inch a picture keeps; null for the default (300 print, 150 screen).</summary>
    public int? MaxDpi { get; init; }

    /// <summary>The language of the document and its strings, such as <c>en</c>.</summary>
    public string Language { get; init; } = "en";

    /// <summary>The pixels per inch pictures are embedded at.</summary>
    public int Dpi => MaxDpi ?? (Screen ? 150 : 300);
}

/// <summary>How far an export is: the page being rendered of how many.</summary>
/// <param name="Page">Pages done.</param>
/// <param name="Pages">Pages in all.</param>
public readonly record struct OutputProgress(int Page, int Pages)
{
    /// <summary>From 0 to 1.</summary>
    public double Fraction => Pages == 0 ? 1 : (double)Page / Pages;
}

/// <summary>The output formats registered at a composition root (Desktop, CLI, MCP); nothing else knows the concrete formats.</summary>
/// <param name="formats">The formats.</param>
public sealed class OutputRegistry(IEnumerable<IOutputFormat> formats)
{
    /// <summary>All formats, in the order they were registered.</summary>
    public IReadOnlyList<IOutputFormat> All { get; } = [.. formats];

    /// <summary>The format with an id, or null.</summary>
    /// <param name="id">Such as <c>photobook</c>.</param>
    public IOutputFormat? Get(string id) => All.FirstOrDefault(f => f.Id == id);

    /// <summary>The formats that render a production kind.</summary>
    /// <param name="kind">The kind.</param>
    public IReadOnlyList<IOutputFormat> For(ProductionKind kind) => [.. All.Where(f => f.Kinds.Contains(kind))];
}

/// <summary>
/// A file format a production can be exported to, such as the PDF of a photo book or the MP4 of a video.
/// Each format is its own project registered at the composition root; adding one changes nothing in Core.
/// </summary>
public interface IOutputFormat
{
    /// <summary>The format's stable id, such as <c>pdf</c> or <c>mp4</c>.</summary>
    string Id { get; }

    /// <summary>The production kinds it renders.</summary>
    ValueList<ProductionKind> Kinds { get; }

    /// <summary>The key of its icon, shown where the format is named.</summary>
    string IconKey { get; }

    /// <summary>What it can carry.</summary>
    OutputCapabilities Capabilities { get; }

    /// <summary>What would go wrong or look worse in an export, such as missing fonts or small photos.</summary>
    /// <param name="project">The project.</param>
    /// <param name="production">The production to export.</param>
    /// <param name="options">How the export is to be made.</param>
    ValueList<Diagnostic> Prepare(Project project, Id<Production> production, OutputOptions options);

    /// <summary>Writes the export.</summary>
    /// <param name="project">The project.</param>
    /// <param name="production">The production to export.</param>
    /// <param name="options">How the export is to be made.</param>
    /// <param name="target">Where to write.</param>
    /// <param name="progress">Pages done of how many.</param>
    /// <param name="cancellation">Stops the export; a partial file is removed.</param>
    /// <returns>The files written.</returns>
    Task<IReadOnlyList<string>> RenderAsync(Project project, Id<Production> production, OutputOptions options, OutputTarget target, IProgress<OutputProgress>? progress, CancellationToken cancellation);
}

/// <summary>What a media source can do beyond listing files.</summary>
[Flags]
public enum SourceCapabilities
{
    /// <summary>Listing and reading only.</summary>
    None = 0,

    /// <summary>It has albums.</summary>
    Albums = 1,

    /// <summary>It can search by time range.</summary>
    TimeSearch = 2,

    /// <summary>It provides thumbnails itself.</summary>
    Thumbnails = 4,

    /// <summary>It reports what changed since the last listing.</summary>
    ChangeDetection = 8,
}

/// <summary>One item a source lists, with the metadata it knows without opening the file.</summary>
/// <param name="SourceRef">Where the source keeps it: a relative path or an asset id.</param>
/// <param name="Name">The file name.</param>
/// <param name="MediaType">The media type, such as <c>image/jpeg</c>.</param>
/// <param name="Length">Size in bytes.</param>
/// <param name="Modified">When the file last changed, when known.</param>
/// <param name="Details">What the source already knows of it, so the catalogue need not open the file; null when it must.</param>
public sealed record SourceEntry(string SourceRef, string Name, string MediaType, long Length, Instant? Modified, SourceDetails? Details = null);

/// <summary>What a server knows of an item without the original being downloaded, such as Immich's EXIF.</summary>
/// <param name="Taken">When it was taken, as an instant.</param>
/// <param name="Wall">The camera's wall-clock time.</param>
/// <param name="Latitude">GPS latitude.</param>
/// <param name="Longitude">GPS longitude.</param>
/// <param name="Camera">Make and model.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Panorama">Whether it is a 360° panorama.</param>
/// <param name="Place">The server's place name, such as "Kyoto, Japan".</param>
/// <param name="Linked">The reference of a linked item, such as a Live Photo's video.</param>
/// <param name="Rating">Stars from 0 to 5 as the source keeps them; null when not known.</param>
/// <param name="Favorite">Whether the server marks it as a favourite.</param>
public sealed record SourceDetails(Instant? Taken, LocalDateTime? Wall, double? Latitude, double? Longitude, string? Camera, int Width, int Height, bool Panorama, string? Place = null, string? Linked = null, int? Rating = null, bool Favorite = false);

/// <summary>What to ask a server for: albums and a time range, each optional; place is filtered on this computer.</summary>
/// <param name="Albums">Album ids, or none for the whole library.</param>
/// <param name="From">Taken at or after.</param>
/// <param name="To">Taken before.</param>
public sealed record SourceQuery(ValueList<string> Albums, Instant? From = null, Instant? To = null)
{
    /// <summary>Everything.</summary>
    public static SourceQuery All { get; } = new([]);
}

/// <summary>An album on a server.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Count">How many items it holds.</param>
public sealed record SourceAlbum(string Id, string Name, int Count);

/// <summary>What a health check found: the server version, rights the key lacks, and notes.</summary>
/// <param name="Reachable">Whether the server answered and accepted the key.</param>
/// <param name="Version">The server's version, such as 2.1.0.</param>
/// <param name="Missing">Rights the key lacks, by the server's names.</param>
/// <param name="Notes">String keys of notes, such as an older server than the one pinned.</param>
public sealed record SourceHealth(bool Reachable, string? Version, ValueList<string> Missing, ValueList<string> Notes);

/// <summary>A server source (Immich): asked for albums and time ranges, with its own thumbnails and a health check.</summary>
public interface IServerSource : IMediaSource
{
    /// <summary>Checks the server and the key.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellation">Stops it.</param>
    Task<SourceHealth> CheckAsync(MediaSource source, CancellationToken cancellation);

    /// <summary>The albums.</summary>
    /// <param name="source">The source.</param>
    /// <param name="cancellation">Stops it.</param>
    Task<IReadOnlyList<SourceAlbum>> AlbumsAsync(MediaSource source, CancellationToken cancellation);

    /// <summary>The items an album and time range hold, with their details.</summary>
    /// <param name="source">The source.</param>
    /// <param name="query">Albums and time.</param>
    /// <param name="cancellation">Stops it.</param>
    IAsyncEnumerable<SourceEntry> ListAsync(MediaSource source, SourceQuery query, CancellationToken cancellation);

    /// <summary>The server's thumbnail of an item, or null.</summary>
    /// <param name="source">The source.</param>
    /// <param name="sourceRef">The item.</param>
    /// <param name="cancellation">Stops it.</param>
    Task<byte[]?> ThumbnailAsync(MediaSource source, string sourceRef, CancellationToken cancellation);
}

/// <summary>
/// The operating system's secret store (Windows Credential Manager, the macOS keychain, Linux Secret Service).
/// Secrets such as Immich keys live only here: never in the project, a log or a file of Jourfin's.
/// </summary>
public interface ISecretStore
{
    /// <summary>A secret, or null.</summary>
    /// <param name="key">Its name, such as <c>immich/&lt;source id&gt;</c>.</param>
    /// <param name="cancellation">Stops it.</param>
    Task<string?> ReadAsync(string key, CancellationToken cancellation = default);

    /// <summary>Stores a secret.</summary>
    /// <param name="key">Its name.</param>
    /// <param name="value">The secret.</param>
    /// <param name="cancellation">Stops it.</param>
    Task WriteAsync(string key, string value, CancellationToken cancellation = default);

    /// <summary>Forgets a secret.</summary>
    /// <param name="key">Its name.</param>
    /// <param name="cancellation">Stops it.</param>
    Task DeleteAsync(string key, CancellationToken cancellation = default);

    /// <summary>Whether the store could not keep secrets and holds them for this session only.</summary>
    bool SessionOnly { get; }
}

/// <summary>
/// A place photos and videos come from, such as a folder or an Immich server. Browsing a source never adds
/// anything to the project; importing does.
/// </summary>
public interface IMediaSource
{
    /// <summary>The kind it implements.</summary>
    SourceKind Kind { get; }

    /// <summary>What it can do.</summary>
    SourceCapabilities Capabilities { get; }

    /// <summary>Lists what the source has.</summary>
    /// <param name="source">The source's settings in the project.</param>
    /// <param name="cancellation">Stops the listing.</param>
    IAsyncEnumerable<SourceEntry> ListAsync(MediaSource source, CancellationToken cancellation);

    /// <summary>Opens an item's original bytes.</summary>
    /// <param name="source">The source's settings in the project.</param>
    /// <param name="sourceRef">The item, as listed.</param>
    /// <param name="cancellation">Stops the read.</param>
    Task<Stream> OpenAsync(MediaSource source, string sourceRef, CancellationToken cancellation);
}

/// <summary>What a template is for.</summary>
public enum TemplateKind
{
    /// <summary>A page of a book or calendar.</summary>
    Page,

    /// <summary>A slide.</summary>
    Slide,

    /// <summary>A video scene.</summary>
    Scene,

    /// <summary>A reusable element, such as a captioned photo.</summary>
    Element,

    /// <summary>Colours, fonts and spacing.</summary>
    Theme,

    /// <summary>Page sizes and durations for a kind of production.</summary>
    Preset,
}

/// <summary>A template's identity and purpose.</summary>
/// <param name="Id">The id, such as <c>jourfin.pages.two-photos-map</c>.</param>
/// <param name="Version">Its version; a project pins the one it embeds.</param>
/// <param name="Kind">What it is for.</param>
/// <param name="Kinds">The production kinds it serves.</param>
public sealed record TemplateInfo(string Id, string Version, TemplateKind Kind, ValueList<ProductionKind> Kinds);

/// <summary>Where templates are found: built in, in the user's folder, or embedded in the project.</summary>
public interface ITemplateCatalog
{
    /// <summary>Every template the catalogue knows.</summary>
    IReadOnlyList<TemplateInfo> Templates { get; }

    /// <summary>A template by id, or null.</summary>
    /// <param name="id">The template's id.</param>
    TemplateInfo? Find(string id);
}

/// <summary>A map style, such as an offline outline map or an online street map the user allowed.</summary>
public interface IMapStyle
{
    /// <summary>The style's id, such as <c>jourfin.maps.outline</c>.</summary>
    string Id { get; }

    /// <summary>The string key of its name.</summary>
    string NameKey { get; }

    /// <summary>Whether it draws from bundled data only. Online styles are opt-in and say what they send.</summary>
    bool Offline { get; }

    /// <summary>The tile provider it draws under its overlays, for online styles; null for offline ones.</summary>
    string? Tiles { get; }

    /// <summary>Whether outputs may use it; the editors' online background may not.</summary>
    bool ForOutputs { get; }

    /// <summary>The attribution baked into every map drawn with it, or null when none is needed.</summary>
    string? Attribution { get; }
}

/// <summary>What a trip folder holds, enough to list it before linking.</summary>
/// <param name="Path">The trip folder.</param>
/// <param name="Title">The trip's title.</param>
/// <param name="Start">The first day, when planned.</param>
/// <param name="End">The last day, when planned.</param>
/// <param name="Commit">The latest version.</param>
public sealed record TripSummary(string Path, string Title, LocalDate? Start, LocalDate? End, string? Commit);

/// <summary>Reads trips. <c>Jourfin.Trip</c> implements it over TravelRepo; Core never sees TravelRepo types.</summary>
public interface ITripSource
{
    /// <summary>Describes the trip in a folder, or null when the folder holds none.</summary>
    /// <param name="path">The folder.</param>
    /// <param name="cancellation">Stops the read.</param>
    Task<TripSummary?> DescribeAsync(string path, CancellationToken cancellation);
}

/// <summary>A person on a photo, as a source or a recogniser reports them.</summary>
/// <param name="Name">The name the provider has.</param>
/// <param name="TripPerson">The matching trip person, when known.</param>
/// <param name="Face">Where the face is, as fractions of the picture, when known.</param>
public sealed record PersonOnMedia(string Name, Guid? TripPerson, Rect? Face);

/// <summary>
/// People on photos from a source (Immich, Apple Photos) or a future local recogniser. v1 ships no
/// implementation; tags are all it has. Nothing else may assume there is none.
/// </summary>
public interface IPeopleProvider
{
    /// <summary>The people on an item.</summary>
    /// <param name="item">The library item.</param>
    /// <param name="cancellation">Stops the lookup.</param>
    Task<ValueList<PersonOnMedia>> PeopleAsync(MediaItem item, CancellationToken cancellation);
}

/// <summary>A named place near a position.</summary>
/// <param name="Name">The place's name.</param>
/// <param name="Country">The country's ISO 3166-1 alpha-2 code.</param>
/// <param name="DistanceMetres">How far the position is from it.</param>
public sealed record PlaceName(string Name, string Country, double DistanceMetres);

/// <summary>Place names for chapter titles without a trip, from bundled offline data.</summary>
public interface IGazetteer
{
    /// <summary>The nearest named place, or null when none is near enough.</summary>
    /// <param name="latitude">Degrees north.</param>
    /// <param name="longitude">Degrees east.</param>
    PlaceName? Nearest(double latitude, double longitude);
}

/// <summary>A video codec.</summary>
public enum VideoCodec
{
    /// <summary>H.264 in MP4, the default.</summary>
    H264,

    /// <summary>H.265 in MP4.</summary>
    H265,

    /// <summary>VP9 in WebM.</summary>
    Vp9,
}

/// <summary>How a video is encoded.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="FramesPerSecond">Frame rate.</param>
/// <param name="Codec">The codec.</param>
public sealed record VideoSettings(int Width, int Height, double FramesPerSecond, VideoCodec Codec);

/// <summary>One video being written: frames in, a file out.</summary>
public interface IVideoSession : IAsyncDisposable
{
    /// <summary>Adds a frame of RGBA pixels, row by row.</summary>
    /// <param name="rgba">The pixels.</param>
    /// <param name="cancellation">Stops the encoding.</param>
    ValueTask WriteFrameAsync(ReadOnlyMemory<byte> rgba, CancellationToken cancellation);

    /// <summary>Finishes the file.</summary>
    /// <param name="cancellation">Stops the encoding.</param>
    Task CompleteAsync(CancellationToken cancellation);
}

/// <summary>A decoded video frame.</summary>
/// <param name="Time">Its time in the source.</param>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="Rgba">The pixels, RGBA, row by row.</param>
public sealed record VideoFrame(Duration Time, int Width, int Height, ReadOnlyMemory<byte> Rgba);

/// <summary>
/// Decodes videos and motion photo clips: single frames for stills and thumbnails, a stream of frames for
/// clips. The implementation runs ffmpeg; Core only knows this contract.
/// </summary>
public interface IVideoDecoder
{
    /// <summary>The frame shown at a time.</summary>
    /// <param name="path">The video file.</param>
    /// <param name="at">The time in the video.</param>
    /// <param name="maxSize">The longest side to scale down to, or null for the full size.</param>
    /// <param name="cancellation">Stops the decoding.</param>
    Task<VideoFrame> FrameAtAsync(string path, Duration at, int? maxSize, CancellationToken cancellation);

    /// <summary>Frames of a range at a frame rate, in order.</summary>
    /// <param name="path">The video file.</param>
    /// <param name="range">The range in the video.</param>
    /// <param name="framesPerSecond">The frame rate to sample at.</param>
    /// <param name="cancellation">Stops the decoding.</param>
    IAsyncEnumerable<VideoFrame> FramesAsync(string path, ClipRange range, double framesPerSecond, CancellationToken cancellation);
}

/// <summary>Encodes videos. The implementation runs ffmpeg; Core only knows this contract.</summary>
public interface IVideoEncoder
{
    /// <summary>Whether an encoder is available, and which.</summary>
    string? Describe();

    /// <summary>Starts a video.</summary>
    /// <param name="settings">How to encode.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="cancellation">Stops the start.</param>
    Task<IVideoSession> StartAsync(VideoSettings settings, string path, CancellationToken cancellation);
}
