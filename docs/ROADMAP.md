# Roadmap

Milestones are vertical slices: each ends with something a person can use. Version numbers follow
Jourfold's practice (`Directory.Build.props` is the single source; releases are tagged `v<Version>`).
Dates are not promised.

## 0.1 Skeleton and format

- Solution, projects, CI on three platforms, lock files, notices check, brand drawings.
- `Jourfin.Core` document model and command bus with undo.
- `Jourfin.Format`: read and write `.jourfin`, schemas, unknown-field preservation, atomic save, fixtures
  `minimal` and `unknown-extensions`, property tests for round trips.
- `Jourfin.Cli`: `new`, `info`, `validate`.
- Desktop shell as Jourfold's: start screen (project library), sidebar with lockup and version, project
  switcher, two-line header with the bell, inspector, About and Settings dialogs, empty
  Collect/Arrange/Produce pages, Light/Dark, en/de.
- Brand: `monochrome.svg`, `wordmark.svg`, lockups and a 16 px pass on `small.svg` for the chosen mark;
  `eng/brand.py` drawings, kind icons through `eng/icons.py`, and `eng/appicons.cs` (PNG sizes, `.ico`,
  `.icns`) generated from `mark.svg`.
- Releases as Jourfold's from the start (docs/RELEASES.md): release workflow, notes in `docs/releases`,
  `CHANGELOG.md`, What's new and the list of changes in the app, install scripts for Linux, macOS and
  Windows, the update check, code names with sea creatures. 0.1.0 is the first release made this way.
- Tasks for this milestone: `docs/tasks/0.1/`.

## 0.2 Collect

- Folder source, media catalogue, metadata, thumbnails, SQLite cache, import progress.
- Recordings and tracks (TRACKS.md): import of GPX, FIT, TCX, KML/KMZ, GeoJSON, Dawarich, OwnTracks and Google location history
  (only the chosen range is stored); many files at once with the join suggestion; files attached to a linked
  trip's items read on every update, with a track per item; duplicate detection; track recipes with recording
  ranges, cuts, moved points, drawn parts snapped to photos and recordings, photo paths and legs (flight arcs,
  ferries); joins; filters for spikes, smoothing, simplification, pauses and elevation; format 1.1 with its
  migration and the `tracks` feature.
- Track editor: parts list, map with photos chosen by selectors, elevation and speed profile by time or
  distance with a shared range selection, cut, keep, split, join, draw, legs, statistics; keyboard and screen
  reader equivalents; every step a command.
- Online map background for the editors, opt-in: OpenStreetMap raster tiles used as Jourfold uses them,
  with a configurable server; `IMapTileProvider` for providers (OPEN_QUESTIONS #48).
- `Jourfin.Trip`: link one or several Jourfold trips, snapshots, chapters per day. `--from-trip`.
- Follow versions: a watcher on linked trips' refs applies each new Jourfold version within seconds as
  one undoable "Updated from trip" step, overrides kept; notice and "Use them now" for unsaved Jourfold
  changes; per-trip Versions / Every change / Off; headless test with a real TravelRepo commit while the
  project is open.
- Implicit "Added files" source for drag and drop, paste and file dialogs.
- Videos, motion photos and 360° in the library: ffmpeg discovery and the pinned fallback (moved here from
  0.5), `IVideoDecoder`, poster frames, motion photo splitting and Live Photo pairing, 360° detection with
  the "Treat as 360°?" suggestion, raw-file hint; fixtures with generated media (VIDEO_AND_360.md).
- Timeline fusion from tracks and media placement with provenance; camera clock calibration (auto and manual).
- Timeline page and the whole-trip map with offline `outline` and `minimal` styles (Natural Earth
  bundled).
- Fixtures: `tokyo`, `hamburg`, `new-zealand` with synthetic media and recordings; `tracks`; one recording
  fixture per format; `older-version-track` for the 1.0 → 1.1 migration.

- Tasks for this milestone: `docs/tasks/0.2/`.

## 0.3 Arrange and the first book

- Template packages, built-in page templates (cover, chapter opener with map, one to four photos, text
  page, trip summary), the default theme, presets for A4 and square.
- Project creation dialog with the storage mode (portable or linked) explained.
- Storyboard generation and suggestion scoring; "Build a first draft".
- Rendering: scene graph, photos with crop/rotate/mirror/zoom, text with bundled fonts, maps with tracks
  (per-track styles, provenance, start, end, photo and pause markers) and markers, shapes.
- Online map style for outputs, opt-in: OpenFreeMap vector tiles drawn by Jourfin (a MapLibre style subset),
  sharp in print, attribution baked in (moved here from 1.x `street-vector`).
- Tilted map view (2.5D) with a fixed camera: the map as a plane, the track lifted by its elevation with a
  curtain (TRACKS.md §5.3).
- `elevation_profile` element by distance or time with trimmed pauses; track statistics bindings (moved
  here from 0.5).
- Canvas editor with selection, move, resize, rotate, crop mode, inspector, undo; keyboard equivalents;
  headless tests.
- Photo book PDF output with bleed and diagnostics. Reference render tests.
- Stills from videos and motion photos with the frame picker; 360° flat view, panorama strip and little
  planet; checked with a DJI Osmo 360 export.
- Library and import browser with filters (date, place and radius, camera, source, suggested for trip);
  reference-counted removal.
- Calendar kind: `calendar_grid` element with localized names, week start and week numbers, free marks;
  month and week layouts switchable; presets; month strip with a per-trip filter. Rendered by the same
  PDF path.
- Launchable from Jourfold (Jourfold change: launcher file detection, menu entry, strings, test).
- Free order from day one: a project without trip, times or positions builds the same book from named
  chapters in the user's order; the Timeline page shows its empty state; fixture `no-times`.
- Immich source (moved here from 0.6, OPEN_QUESTIONS #49, #50): server address and a read-only API key in the OS
  secret store; the import browser lists what the server has by album, time range and place, combinable, with
  the trip's dates and places as the default; server thumbnails, originals downloaded only for what is
  imported; Live Photos as one item; a health check that names missing permissions.
- MCP server, first version (moved here from 0.4, #49): attached to the running app and headless; the reading
  tools, the editing tools for media, places, clocks, chapters, pages and elements, `render_preview`, the agent
  guide, and "Connect an AI assistant" in Settings.

**First usable release**: a trip from Jourfold plus photos from a folder or from Immich become a PDF photo book,
built by hand or by an assistant.

Tasks for this milestone: `docs/tasks/0.3/`.

## 0.4 Slideshow and assistant

- Time in productions: durations, transitions; slideshow HTML output, slideshow PDF target (one slide
  per landscape page) and in-app presentation mode.
- MCP tools for time (moved forward with the server, #49): durations, transitions and `render_preview` of a
  frame at a time.
- Video clips in slides (trim, volume, speed) in HTML and presentation mode, motion photo clips, moving
  360° views by keyframes; audio playback decision (ADR).
- Route animation in slideshows and the presentation mode: the track draws itself, paced by time or
  distance, with a head symbol (plane, walker, ferry …) or an image, photos popping up along the way, the
  profile cursor in step; tilted maps with keyframes.
- Perspective transform for photos; element templates (captioned photo, day badge, statistics).
- `terrain-soft` and `night` map styles; globe projection for whole-trip maps.
- Font handling: user font files bundled, system fonts never; diagnostics and "Add a font file".
- Offline gazetteer for chapter titles without a trip.

## 0.5 Video

- Motion templates (including 360° look-around), video clips with sound mixed under the music, moving
  360° views of photos and videos, route animation with follow, orbit, fly-along and reveal on tilted maps,
  frame renderer, ffmpeg encoder, presets 1080p (default) and 4K, H.264 default with H.265 and VP9/WebM options, audio
  files with fades and loudness normalization.
- Chapter and trip statistics.
- Linked mode and re-link flow; missing originals diagnostics.

## 0.6 Polish

- Following sources: a source can be followed, so what is new in it (an Immich album, a folder, a time range)
  joins the library by itself when the project opens or on request, with a notice in the bell; what the person
  removed does not come back. Every source kind can be followed, the ones of 1.x too (Nextcloud, Apple
  Photos, and later OneDrive, Google Photos, iCloud). Immich re-linking when the server moves.
- Routing opt-in (drawn parts and legs follow roads or paths).
- Privacy options in exports (strip metadata, hide places, round coordinates).
- Screenshot capture tool and README screenshots; user guide; macOS notarisation and Windows code
  signing.

## 0.7 Trips from GitHub

- "Link a trip → From GitHub" with TravelRepo's `GitHubProvider` and Git libraries: device-flow sign-in
  with the same GitHub App as Jourfold, repository search with progress, read-only clone into the cache,
  remote URL and commit in the project, "Update from trip" by fetch.
- "Use Jourfold's sign-in" (explicit, one-way copy of the token from Jourfold's secret store entry).
- Settings → GitHub; shared trips on the start screen; tests with a fake secret store and TravelRepo's
  HTTP seam, no live GitHub in CI.

## 1.0 Acceptance

- Acceptance matrix like Jourfold's `V1_ACCEPTANCE_CRITERIA.md`: every documented behaviour verified on
  Windows, macOS, GNOME and KDE, Light and Dark, en and de.
- Format 1.0 frozen; migration tests from every 0.x fixture.
- Without a trip: from a folder of photos with no trip, no times and no GPS, a photo book and a photo
  calendar are made and exported as PDF on Windows, macOS and Linux, in the person's order, with nothing
  asking for a date or a place the photos do not have. A fixture and one reference PDF each hold it.

## 1.x, in rough order

- Media sources: Nextcloud/WebDAV, then Apple Photos (macOS, with its people), then phone over USB (MTP);
  OneDrive, Google Photos and iCloud as candidates. Each can be followed (0.6).
- Map styles: more providers behind `IMapTileProvider` (a Protomaps PMTiles extract for offline regions,
  satellite imagery where printing is allowed); `relief` with hill shading from an opt-in elevation service or a bundled coarse raster.
- People on photos through `IPeopleProvider`: Immich people, Apple Photos people.
- Trip summary poster output; PPTX slideshow; EPUB; GIF/WebP teaser.
- Elevation from an elevation model for drawn parts and legs; real terrain under the tilted view; GPX export
  of a track.
- RAW decoding; HEIC on Linux without system codecs.
- Online geocoder opt-in to refine chapter titles below the offline gazetteer's level.
- Writing the PDF back to the trip as a TravelRepo document; TravelRepo extension for tracks, so Jourfold
  can show the recorded route.
- CMYK/ICC and PDF/X for print services.
- Full PDF/UA: every drawn path marked as content or artifact, checked with a validator such as veraPDF
  (the photo book is a tagged PDF with described figures since 0.3, ADR-006).
- Audio ducking and per-chapter music in videos.

## Ideas, not scheduled

Recorded so they are not forgotten; none is planned for v1 or the release after it.

- 360°: an interactive viewer in the HTML slideshow; exporting a 360° video; stitching raw dual-fisheye
  files (DJI Osmo 360, Insta360, GoPro Max) in Jourfin.
- Calendar extras: holiday sets per country and region, moon phases, sunrise and sunset, school holidays.
- Local face recognition behind `IPeopleProvider`.
- A second `.jourfin` project as a media source.
- Historical weather on chapter pages.
- Photo book service upload through a provider API.
- Stickers: small decorative pictures (a bundled set and the user's own transparent PNG or SVG) placed on
  pages like photos. Wanted, but not important.

## After 1.0: mobile companion and collaboration

Both are wanted and both are kept possible by v1's rules (ARCHITECTURE.md §21): no Avalonia below
`Jourfin.UI`, serializable commands with entity ids, UUID identity and per-entity files in the format.

- **Mobile companion**: choose photos for chapters and review the storyboard on the phone; the project
  file or a stream of commands syncs with the desktop. Starts as an Avalonia mobile project on top of the
  same libraries, like Jourfold's mobile app.
- **Collaboration**: two people on one project, with a three-way merge of `.jourfin` files at the entity
  level and typed conflicts in plain language, the way TravelRepo merges trips. Needs a format-level
  design (base version tracking inside the file) before implementation.
