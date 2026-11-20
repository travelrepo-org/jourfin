# Media sources

Photos, videos and tracks come from outside. Sources are capability-based adapters; the catalogue in
`Jourfin.Media` is what the rest of Jourfin sees.

## 1. Contract

```csharp
namespace Jourfin.Core.Media;

public interface IMediaSource
{
    SourceId Id { get; }
    SourceKind Kind { get; }                       // "folder", "immich", ...
    SourceCapabilities Capabilities { get; }       // Albums, TimeRange, ServerThumbnails, Watch, Videos
    IAsyncEnumerable<SourceItem> EnumerateAsync(SourceQuery query, CancellationToken ct);
    Task<Stream> OpenOriginalAsync(SourceItemRef item, CancellationToken ct);
    Task<Stream?> OpenThumbnailAsync(SourceItemRef item, int longestSide, CancellationToken ct);
    Task<SourceHealth> CheckAsync(CancellationToken ct);  // reachable, credentials ok, root exists
}
```

`SourceItem` carries the stable reference (path or asset id), name, media type, size, modification time
and whatever metadata the source already knows (Immich knows EXIF and GPS server-side; a folder knows
nothing until the file is read). The catalogue completes metadata by reading the original or a server
thumbnail with embedded EXIF when the source allows.

Sources never write. They never contact anything the user has not configured. A source with a secret
(API key) stores only a secret reference; the secret lives in `ISecretStore`.

## 2. Folder source

- Root path, include and exclude globs, recursive. Follows no symlinks outside the root.
- Reads EXIF/XMP with `MetadataExtractor`; HEIC/HEIF through the platform or a managed decoder (decision
  in the media slice; macOS and Windows have system codecs, Linux needs libheif or a managed fallback).
  RAW: sidecar JPEG preferred, otherwise embedded preview; full RAW decoding is a roadmap item.
- Videos: duration, dimensions, frame rate, sound, creation time, GPS and spherical (360°) metadata via
  ffprobe; poster frames for the grid through `IVideoDecoder`.
- Motion photos (Samsung, Google) are split from their JPEG or HEIC container into photo and clip; iPhone
  Live Photos are paired with their `.MOV`. Either becomes one library item (VIDEO_AND_360.md §1).
- 360°: GPano XMP for photos, spherical metadata for videos; raw dual-fisheye files are listed with a hint
  to export them from the camera's app.
- Change detection by modification time and size; hashing on first import and when those change.
- Re-link: when a root is missing, the user picks the new root; items match by relative path, then by hash.

## 3. Immich source

- Server URL plus API key (secret store). Capabilities: Albums, TimeRange, ServerThumbnails, Videos.
- Enumerates an album or a time range (the trip's dates by default) through the Immich REST API, uses
  server thumbnails for the browser and downloads originals only for placed items or on request.
- Immich already has EXIF, GPS and often reverse-geocoded place names; Jourfin takes them as `measured`
  positions when they come from the file and as `inferred` when Immich derived them from an album
  location. Clock calibration still applies to the wall time.
- Live Photos come with Immich's linked video asset and become one item with their clip, as from a folder.
- Pinned API version; a health check reports version mismatches as a warning, not a failure.
- Nothing is sent to the server but the queries and the asset ids requested. The source settings say so.

## 4. Tracks

Recordings come in as GPX, FIT, TCX, KML/KMZ, GeoJSON, Dawarich, OwnTracks and Google location history (TRACKS.md §2), from files,
folders or by dropping many files at once; `IRecordingReader` in `Jourfin.Geo` has one reader per format and
more can be registered. The original is an asset in the project and the parsed points are stored in the
document for fast access. A recording remembers its device so camera-to-device matching can be suggested.
Long histories (Google location history, a Dawarich export, an OwnTracks Recorder file) are cut to the chosen time range before anything is stored. What outputs show is a
track made from recordings in the track editor.

## 5. Catalogue

Two catalogues are kept apart: the **source catalogue** (everything the sources have, with metadata and
thumbnails) lives in the local SQLite cache and is what the import browser shows and filters; the
**library** is the part the user imported into the project and is what the project file holds. Browsing
never changes the project.

`MediaCatalog` in `Jourfin.Media` owns:

- scanning sources into the source catalogue, and import jobs from it into the library, with progress
  and cancellation; files are hashed and metadata extracted in parallel with a
  bounded degree of parallelism; the UI stays responsive,
- thumbnail and proxy generation (two sizes: 320 px for grids, 1600 px for the canvas while editing;
  the original for export), stored in the local SQLite cache keyed by hash, so re-importing a known
  photo is instant,
- duplicate detection by hash and near-duplicate grouping by time and perceptual hash (bursts),
- suggestion scoring per chapter: coverage of the chapter's time, variety of places, rating, sharpness
  estimate (variance of Laplacian on the proxy), penalty for near-duplicates. No face recognition and no
  ML model in v1; the scoring is explainable and shown ("picked for: morning, Fushimi Inari, sharp").
  Suggestions are suggestions: the chosen set is the user's, and a rebuild only touches photos the user
  has not chosen or removed.

## 5a. People

v1 knows people only as tags: the trip's people (when linked) or free text. The seam for more is
`IPeopleProvider` in Core: a source may report people per item (Immich has recognised people with names;
Apple Photos has them too), and a local recogniser could implement the same interface later. The
catalogue stores provider people as tags with a `people_source` so they can be mapped to trip people and
corrected. Nothing in v1 implements the interface; nothing may assume it stays empty.

## 6. Privacy notes

- Thumbnails and metadata are cached locally; deleting the cache loses nothing in the project.
- EXIF may contain more than time and GPS (serial numbers, owner name). The project stores what it
  needs; exports can strip metadata (OUTPUTS.md).
- Immich keys are never written to disk outside the secret store, never logged, never in the project.

## 7. Adding a source

1. New project `Jourfin.Media.<Name>` referencing Core and Media.
2. Implement `IMediaSource`; declare capabilities honestly.
3. Add the settings UI as declarative fields (`SourceSettingsSchema`) so the desktop app renders it with
   its own design system; no custom views in the source project.
4. Register at the composition roots; add strings; add a test with a mocked HTTP boundary or a temp folder.

Planned next, in this order: Nextcloud/WebDAV, Apple Photos (macOS only, behind a platform service, with
its people as `IPeopleProvider`), a phone over USB (MTP; platform-specific). Google Photos is not planned:
its API no longer allows reading a library. A second Jourfin project as a source is a possible later item.
