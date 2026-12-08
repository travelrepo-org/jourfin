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
    SourceCapabilities Capabilities { get; }       // Albums, TimeRange, Place, ServerThumbnails, Watch, Videos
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
- Reads EXIF, XMP and IPTC with `MetadataExtractor`, HEIC included; HEIC pixels come from the bundled ffmpeg on
  every system (ADR-005).
  RAW: sidecar JPEG preferred, otherwise embedded preview; full RAW decoding is a roadmap item.
- Videos: duration, dimensions, frame rate, sound, creation time, GPS and spherical (360°) metadata via
  ffprobe; poster frames for the grid through `IVideoDecoder`.
- Motion photos (Samsung, Google) are split from their JPEG or HEIC container into photo and clip; iPhone
  Live Photos are paired with their `.MOV`. Either becomes one library item (VIDEO_AND_360.md §1).
- 360°: GPano XMP for photos, spherical metadata for videos; raw dual-fisheye files are listed with a hint
  to export them from the camera's app.
- Change detection by modification time and size; hashing on first import and when those change.
- Re-link: when a root is missing, the user picks the new root; items match by relative path, then by hash.

## 1a. Linked originals that change or go missing

In a linked project the originals stay in their sources. When a project opens, Jourfin checks the linked
folder originals against the hash each was imported with (cheaply: the cache remembers the hash of a file
whose size and time did not change). An original that changed (edited, cropped, painted on elsewhere) or
went missing becomes a check in the bell, never a silent change: the photo's inspector offers "Use the new
version" (time, place, size and thumbnails read again; a crop on a page fills the frame again when the
shape changed; one undo step) and "Re-link…" (another file, its folder becoming a source when it is not one
yet). The export names photos whose original changed ("prints as it is now") and stops at missing ones.
A server item prints from the copy downloaded at import, kept in the local cache, before the server is asked
again, so a book also exports offline.

## 2a. Following a source

Every source kind can be followed (ROADMAP 0.6): what is new in it joins the library by itself. A new kind
of source is not complete until it can be followed. The library stays the one pool: neither the person's
assistant nor anything else searches a source past the library (mcp.md §4).

## 3. Immich source

- Server URL plus API key (secret store). Capabilities: Albums, TimeRange, Place, ServerThumbnails, Videos.
- **Access is read-only** (#50). Jourfin never writes to the server, so the key needs only reading rights:
  reading assets and their metadata, their thumbnails, downloading originals, and reading albums. Current Immich
  servers let a key be limited to such permissions; the exact names are pinned with the API version when the
  source is built. The dialog that adds the server says which to tick, and the health check names any that
  are missing instead of failing vaguely. A key with all rights works too, and the dialog says that less is
  enough; an older server that only offers keys with all rights is accepted with that note.
- **Filters** (the import browser, §5): album (one or several), time range and place, each optional and
  combinable. The default is "suggested for the trip": the linked trip's dates, widened by a day, and its
  places. Album and time are asked of the server; place filters by Immich's place names (city, region,
  country) or by a radius around a point or the trip's places, computed on this computer from the GPS Immich
  reports, so no location is sent to the server. Photos without a position pass a place filter only when the
  user includes them.
- Enumerates through the Immich REST API into the source catalogue, uses server thumbnails for the browser
  and downloads originals only for imported items or on request.
- Immich already has EXIF, GPS and often reverse-geocoded place names; Jourfin takes them as `measured`
  positions when they come from the file and as `inferred` when Immich derived them from an album
  location. Clock calibration still applies to the wall time.
- Live Photos come with Immich's linked video asset and become one item with their clip, as from a folder.
- Pinned API version; a health check reports version mismatches as a warning, not a failure.
- Nothing is sent to the server but the queries and the asset ids requested. The source settings say so.
- As built in 0.3 (T08): `Jourfin.Media.Immich.ImmichSource` against the Immich 2.x API (`server/version`,
  `api-keys/me`, `albums`, `search/metadata` with `albumIds`, `takenAfter`, `takenBefore`,
  `assets/<id>/thumbnail`, `assets/<id>/original`). The key is sent only in the `x-api-key` header and kept
  in the operating system's secret store under `immich/<source id>` (Windows Credential Manager, the macOS
  keychain, Linux Secret Service; for this session only where none is available). The rights checked are
  `asset.read`, `asset.view`, `asset.download` and `album.read`. Albums and dates (widened by a day) go to the
  server; places are filtered locally. Originals are downloaded only for imported items, into the local
  cache, and keep the asset id as `source_ref`; in a linked project they are downloaded again when needed.
  A Live Photo's linked video becomes the photo's clip. Positions from Immich's EXIF are `measured`; Immich
  reports no derived positions through these calls.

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
- stars (XMP `xmp:Rating` for files, `exifInfo.rating` for Immich) and Immich's favourite mark in the source
  catalogue, for the import browser's rating filter and its "best first" order (stars, favourites, near a
  trip place, a burst's repeats last); a catalogue from before reads its files' stars again on the next scan,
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
