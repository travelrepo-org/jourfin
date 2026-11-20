# Jourfin Architecture v0.1

Status: Draft
Date: 2026-11-15
Siblings: Jourfold (planner client), TravelRepo (format and SDK)

## 1. Goals

Jourfin must:

- turn a TravelRepo trip plus photos, videos and GPS tracks into a photo book, a slideshow, a video and
  a photo calendar,
- hold one media library per project that any number of productions reference, so photos are imported
  and stored once,
- work without a trip for a generic photo book,
- keep everything in one portable project file,
- merge positions from tracks, photo metadata and the trip into one timeline and fill gaps honestly,
- render maps in several styles offline,
- lay out pages from declarative templates, with free placement of every element,
- render the same page identically on the editor canvas, in the PDF, in a video frame and in a slideshow,
- make a fourth output format a new project, not a core change,
- make a new media source a new project, not a core change,
- give an AI assistant the same commands the user has, live in the open window,
- run natively on Windows, macOS and Linux with one design language,
- keep the door open for a mobile companion without rewriting the core.

Jourfin reads TravelRepo. It does not own trip data and does not write into trip repositories in v1.

## 2. Decisions locked for v0.1

- Single-file project: a `.jourfin` ZIP container with a YAML manifest and content-addressed assets
  ([ADR-001](adr/ADR-001-single-file-project.md)).
- One renderer: SkiaSharp scene rendering shared by canvas, PDF, video and slideshow
  ([ADR-002](adr/ADR-002-one-renderer.md)).
- MCP through the running app when the project is open; headless otherwise
  ([ADR-003](adr/ADR-003-mcp-through-running-app.md)).
- Templates are files, also the built-in ones. No layout in code.
- Offline map styles ship with bundled Natural Earth vector data; raster or vector tile styles are opt-in.
- Video encoding uses ffmpeg as an external process: a compatible system ffmpeg is preferred, a pinned
  build is bundled as fallback, mirroring Jourfold's Git/MinGit rule.
- .NET 10, Avalonia 12, CommunityToolkit.Mvvm, Noda Time, xUnit v3, as in Jourfold.
- GPL-3.0-or-later for the whole repository.
- Storage mode (portable with originals, or linked with proxies) is chosen when a project is created,
  with both explained; there is no silent default.
- System fonts are never bundled; only user-added font files travel with a project.
- Everything derived is a suggestion with provenance that the user or an assistant can override, and the
  override survives rebuilds (AGENTS.md, "Suggestions, never verdicts").
- No telemetry, no automatic upload, no network access without an explicit opt-in.

## 3. Runtime and language

C# on .NET 10 LTS. All libraries target `net10.0` and avoid desktop-only APIs. Platform-specific code lives
behind interfaces in `Jourfin.Infrastructure` or the desktop project.

TravelRepo is consumed through its public libraries (`TravelRepo.Core`, `TravelRepo.Repository`,
`TravelRepo.Git`, `TravelRepo.Documents`), by project reference when `../travelrepo` exists and otherwise by
package version `TravelRepoVersion` from `Directory.Build.props`, exactly as Jourfold does.

## 4. Solution structure

```text
/
├── src/
│   ├── Jourfin.Core/                 document model, commands, timeline model, provenance, IOutputFormat,
│   │                                 IMediaSource, ITemplateCatalog, validation, diagnostics
│   ├── Jourfin.Format/               .jourfin container: ZIP I/O, YAML, schema validation, migrations,
│   │                                 unknown-field preservation, asset store, font bundling
│   ├── Jourfin.Geo/                  recording readers (GPX, FIT, TCX, KML, GeoJSON, Google history),
│   │                                 track building, EXIF-GPS, timeline fusion, interpolation, inference
│   │                                 from the trip, clock calibration, geodesics, projections, map data
│   ├── Jourfin.Trip/                 TravelRepo adapter: load a trip, extract chapters, places, stays,
│   │                                 transport legs, people; trip reference and re-link
│   ├── Jourfin.Media/                media catalogue, metadata extraction, thumbnails/proxies, dedup,
│   │                                 burst grouping, suggestions; the Folder source
│   ├── Jourfin.Media.Immich/         Immich source (HTTP)
│   ├── Jourfin.Templates/            template packages: manifest, layout language, parameters, bindings,
│   │                                 built-in templates as embedded files
│   ├── Jourfin.Rendering/            SkiaSharp scene renderer: pages → surfaces, map rendering, text
│   │                                 shaping, image transforms, animation sampling
│   ├── Jourfin.Outputs.PhotoBook/    PDF (print and screen), bleed, crop marks, spreads
│   ├── Jourfin.Outputs.Slideshow/    self-contained HTML slideshow + in-app presentation data
│   ├── Jourfin.Outputs.Video/        frame sequencing, transitions, motion, ffmpeg encoding
│   ├── Jourfin.Mcp/                  MCP server over stdio: tools mapped to Core commands, preview images
│   ├── Jourfin.Cli/                  jourfin command line: new, import, build, render, mcp, info
│   ├── Jourfin.Application/          use cases: workspace, recent projects, import jobs, storyboard
│   │                                 generation, undo/redo, assistant bridge, warnings; no Avalonia
│   ├── Jourfin.Infrastructure/       SQLite cache, settings, secret store, ffmpeg and font discovery,
│   │                                 desktop integration (file association, jourfin:// URL, launcher file)
│   ├── Jourfin.UI/                   design tokens, icons, brand drawings, strings (en, de), Icon control
│   └── Jourfin.Desktop/              Avalonia views, view models, canvas editor, inspector, dialogs
├── templates/                        built-in template packages (source of truth, embedded at build)
├── mapdata/                          Natural Earth extracts and their build script
├── schemas/jourfin/1.0/              JSON Schema 2020-12 for manifest, document, templates
├── samples/                          sample projects and synthetic media for tests and screenshots
├── skills/jourfin/SKILL.md           agent guide served by the MCP server
├── tests/
│   ├── Jourfin.Tests/                unit, property, format round trip, geo, templates, headless UI
│   └── Jourfin.RenderTests/          reference renders per output and platform (tolerance compare)
├── assets/branding/, assets/fonts/
├── docs/, eng/, .github/
└── Jourfin.sln
```

Projects are split where a boundary is worth enforcing with a reference, not for size. `Jourfin.Format`,
`Jourfin.Geo`, `Jourfin.Trip`, `Jourfin.Media*`, `Jourfin.Templates`, `Jourfin.Rendering` and
`Jourfin.Outputs.*` depend on `Jourfin.Core` and never on each other except as listed below.

## 5. Dependency boundaries

### Jourfin.Core

Owns:
- the document model: `Project`, `Production`, `Page`, `Element` (photo, video, text, map, shape,
  calendar grid; photo and video share `MediaElement` with stills and 360° views; a closed set until the template language adds kinds), `Theme`, `Chapter`, `Storyboard`,
  all immutable records that compare by content, each with an `Extensions` bag for unknown fields and
  extension namespaces;
- `MediaItem` and `Track` references with provenance;
- the timeline model (`TimelinePosition`, `Provenance`, `ClockOffset`);
- commands (`IDocumentCommand`, `DocumentCommand`) that every client uses, and the `CommandBus` that
  validates and applies them, keeps undo and redo, groups steps and raises `DocumentChanged`;
- suggestions (`Suggested<T>`, `Suggestion<T>`): a derived value with its basis, confidence and reason,
  overridable, with the override kept through every later suggestion;
- library queries (`UsedIn`, reference counts) and the JSON form of commands and the model
  (`CoreJson`, System.Text.Json) for the MCP server and the recovery journal;
- `IOutputFormat`, `IMediaSource`, `ITemplateCatalog`, `IMapStyle`, `ITripSource`, `IPeopleProvider`
  (people on photos from a source or a future recogniser; v1 ships no implementation beyond tags),
  `IGazetteer` (offline place names), `IVideoDecoder` and `IVideoEncoder` (ffmpeg behind them) abstractions;
- typed IDs (UUID v7), units (mm, px, seconds), geometry primitives (`Rect`, `Transform3`);
- diagnostics (`Diagnostic`: stable code, severity, subject, message key and arguments) instead of
  exception messages; the strings live in `Jourfin.UI`.

Must not depend on: Avalonia, SkiaSharp, YAML, ZIP, SQLite, HTTP, ffmpeg, TravelRepo. Core is pure model
and rules. TravelRepo types enter through `Jourfin.Trip`, which maps them to Core concepts.

### Jourfin.Format

Owns: reading and writing `.jourfin`, schema validation, lossless envelope for unknown fields, asset store
(sha256), font bundle, migration between format versions, atomic save. Depends on Core. Uses YamlDotNet
and `System.IO.Compression`.

### Jourfin.Geo

Owns: recording readers per format, track building from recipes (parts, joins, filters: spikes,
smoothing, simplification, pauses, elevation; TRACKS.md), EXIF GPS reading, the fusion algorithm, interpolation
and inference, clock-offset estimation, great-circle arcs, projections, map data access (Natural Earth
shapes, bundled), route simplification, bounds fitting. Depends on Core and Noda Time. No rendering.

### Jourfin.Trip

Owns: opening a TravelRepo trip (folder, specific commit or variant), mapping entities to Core (chapters
from days, places with coordinates, transport legs with from/to/time, stays per night, people, documents
usable as images, trip title/dates/zone), the `TripReference` (path, remote URL, commit, variant) and
re-linking when the folder moved. A project may link several trips; everything derived from a trip
carries its id, and the fusion runs per trip with separate time ranges. Depends on Core and TravelRepo
libraries. Read-only. `TripWatcher` follows a linked local trip's refs (new versions) and, separately, its working tree (only
to report unsaved changes), debounced, with a polling fallback, and raises a typed change set that `Jourfin.Application` turns into one "Updated from trip"
command (jourfold-integration.md §4a). From 0.7 a trip may also come from GitHub: `TravelRepo.Providers.GitHub` for
sign-in and discovery, `TravelRepo.Git` for a read-only clone in Jourfin's cache, the `TripReference`
then carries the remote URL (see jourfold-integration.md §5).

### Jourfin.Media

Owns: `MediaCatalog`, metadata extraction (EXIF, XMP, video container metadata), content hashing, thumbnail
and proxy generation, duplicate and burst detection, the `Folder` source, suggestion scoring (time
coverage, variety, sharpness heuristic, no face recognition in v1). Depends on Core; uses SkiaSharp for
decoding and `MetadataExtractor` for EXIF. Video metadata through ffprobe where available.

### Jourfin.Media.Immich

Implements `IMediaSource` against the Immich REST API: albums, time ranges, download of originals and
thumbnails, API key through `ISecretStore`. Depends on Core and Media. Never used without the user adding
a server.

### Jourfin.Templates

Owns: template package format, discovery (built-in, user folder, project-embedded), parameter schema,
layout resolution (slots → element geometry), bindings (`{{trip.title}}`, `{{chapter.day}}`), theme
resolution. Depends on Core. Built-in templates are embedded resources generated from `/templates`.

### Jourfin.Rendering

Owns: scene graph construction from pages, SkiaSharp rendering to raster, PDF and recordable pictures,
text shaping with HarfBuzz through SkiaSharp, font resolution (project bundle → user fonts → system),
image decode cache, video frames through `IVideoDecoder`, 360° projections (flat view, panorama strip,
little planet; VIDEO_AND_360.md) as one SkSL resampling shared by canvas, PDF and frames, color management (sRGB in v1), map layer rendering (styles, tracks, markers, arcs,
labels, attribution), animation sampling (a page at time t). Depends on Core, Geo (for projections) and
Templates. Headless; no Avalonia.

### Jourfin.Outputs.*

Each implements `IOutputFormat`:
- `OutputCapabilities` (static pages, time, audio, print, interactivity),
- `Kind` (stable id used by the format and the strings) and `MarkKey` (the kind's coloured mark from the
  format's package; the UI shows it wherever the kind is named, never in place of the app mark),
- `Prepare(project, production)` → diagnostics (missing fonts, low-resolution photos, unattributed maps),
- `RenderAsync(project, production, target, progress, cancellation)`.

Depend on Core and Rendering. Video additionally on `Jourfin.Infrastructure`'s ffmpeg locator via an
abstraction (`IVideoEncoder`) defined in Core.

### Jourfin.Mcp

MCP server over stdio using `ModelContextProtocol.Core` (same library as TravelRepo.Mcp). Tools wrap Core
commands and queries. When a running Jourfin has the file open, the server forwards every tool call to it
over a local IPC channel and the app executes the command on its document; otherwise the server loads the
file itself. Depends on Core, Format, Application (for the headless command pipeline) and Rendering (for
`render_preview`). No AI logic.

### Jourfin.Cli

A first-class client: `jourfin new`, `import`, `timeline`, `build` (storyboard), `render`, `mcp`, `info`,
`validate`. Used by CI render tests and by people who want scripts. Depends on Application.

### Jourfin.Application

Owns: workspace (open project, dirty state, autosave of recovery data), recent projects, import jobs and
progress, storyboard generation ("Build a first draft"), hosting Core's command bus per open project, selection model,
warnings, the assistant bridge (IPC endpoint, command execution, change notifications), export jobs.
No Avalonia, no platform APIs.

### Jourfin.Infrastructure

Owns: SQLite cache (thumbnails, metadata index, source catalogues), settings, `ISecretStore`
implementations, ffmpeg discovery and the bundled fallback, system font enumeration, OS integration
(file association for `.jourfin`, `jourfin://` URL scheme, the launcher file Jourfold reads, desktop
notifications), temp and recovery folders.

### Jourfin.UI and Jourfin.Desktop

`Jourfin.UI`: tokens, icons, brand drawings, strings and small controls, shared with a future mobile
app. `Jourfin.Desktop`: Avalonia views and view models, the canvas editor, inspector, timeline strip,
media browser, template gallery, export dialogs, presentation mode, platform integration.

## 6. Document model

```text
Project
├── metadata (title, created, app version, format version)
├── trips[]          TripReference + imported snapshot each (days, places, legs, stays, people);
│                    none, one or several (a calendar spans a year of trips)
├── sources[]        media sources (folder, immich) with re-link information
├── media[]          the library: MediaItem: id, hash, kind, taken time (+ confidence), camera,
│                    dimensions, position (+ provenance), source ref, tags, rating, caption.
│                    Imported once, referenced by any number of productions.
├── tracks[]         Track: id, name, device, segments of points (UTC time, lat, lon, ele?)
├── clocks[]         ClockOffset per camera/device
├── timeline         derived, cached: positions for every media item and the trip path
├── storyboard       chapters → candidate media and map regions (the editable plan)
├── productions[]    Production: kind (photobook, slideshow, video, calendar), preset, theme, pages[]
│                    Any number per project; each references library media by id.
│   └── pages[]      Page: size, duration?, template ref, elements[]
│       └── elements[]  Photo | Video | Text | Map | Shape | CalendarGrid, with geometry, transform, style, bindings
├── themes[]         colors, fonts, spacing (a theme is a template of kind theme)
├── fonts[]          bundled font files with license notes
└── extensions       namespaced unknown data, preserved
```

Rules:
- Every entity has a UUID v7. Identity is never a filename or an index.
- The library is the pool. Importing adds to it; placing on a page references it; removing from a page
  leaves it; removing from the library is only possible when no production references the item, and the
  UI says where it is used. Productions never own media.
- Words: in the interface a production is called by its kind (photo book, slideshow, video, calendar) and
  the list of them "Outputs"; `Production` is the code and format name only. The `.jourfin` file is the
  project.
- Production **kinds** (what the user makes: book, slideshow, video, calendar) and output **formats**
  (what a file is: PDF, HTML, MP4) are separate. A kind brings presets, templates and element types; a
  format renders pages. The calendar kind is rendered by the PDF format with calendar templates and the
  `calendar_grid` element; the slideshow kind has HTML and PDF formats.
- Elements store absolute geometry in the page's unit (mm for print, px for screen) and keep the template
  slot they came from so "re-apply template" works.
- The storyboard is a plan; productions are the result. Rebuilding a production from the storyboard keeps
  pages the user marked as edited.
- Derived data (timeline cache, thumbnails) is marked derived and may be dropped; it is recomputed.

## 7. Command pipeline

```text
UI gesture / MCP tool / CLI
-> IDocumentCommand (validated, serializable)
-> Jourfin.Core.Commands.CommandBus (hosted by the Jourfin.Application workspace)
   -> Validate(document): diagnostics; an error refuses the command and changes nothing
   -> Apply(document): the new immutable Project, the inverse command, the ids touched
   -> undo stack (one step per command, or per group: BeginGroup ... Dispose)
   -> publish DocumentChanged(document, command, do/undo/redo, ids touched)
-> view models, MCP change notifications, autosave recovery journal
```

Commands address everything by id: a position is "before this entity" or "at the end", never an index.
Undo applies the recorded inverse; redo applies the inverse of the inverse. Removals that would leave a
dangling reference are refused with a diagnostic that says where the entity is used (a photo on pages, a
chapter with pages, a trip with chapters). A rebuild proposes through `ApplySuggestions` and cannot
override; validation templates are checked once the template catalogue exists (0.3).

Every mutation goes through this path. Direct mutation of the model from views, view models or the MCP
server is a bug. Commands carry an origin (user, assistant, template rebuild) that shows in history.

## 8. Geo pipeline

See [GEO.md](GEO.md). Summary:

```text
tracks (built from recordings, UTC)  photos (camera local + offset)  trip (zoned schedule, places, legs, stays)
      \              |                               /
       -> normalize to Instant with confidence  <---
       -> clock calibration per camera (auto from overlap, or manual anchor)
       -> fused trip path: measured segments, inferred legs (geodesic arcs), stays as dwell points
       -> position for each media item: measured > interpolated > inferred from trip > manual
       -> chapters: by trip day, or by time/location clustering when there is no trip
```

Provenance is kept per position and rendered differently (shape and label, not color alone).

## 9. Rendering

One scene graph per page. `Jourfin.Rendering` turns a `Page` at time `t` into an `SKPicture`, which the
canvas draws through Avalonia's Skia backend, the PDF output records into `SKDocument`, the video output
rasterizes per frame, and the slideshow output rasterizes once per slide. Templates resolve before
rendering, so the renderer sees only concrete elements.

Image transforms: crop rectangle, rotation, mirror, scale, and a 4×4 perspective matrix for "tilt" effects
(SkiaSharp `SKMatrix44`). Masks: rectangle, rounded, ellipse, custom path from template. Motion for video:
keyframed transform and crop (Ken Burns) sampled per frame.

Text: SkiaSharp with HarfBuzz for shaping, font fallback chain, paragraph layout (SkiaSharp
`SKParagraph`/Skia.Paragraph binding or an in-house line breaker; decision in the first rendering slice).
Fonts resolve from the project bundle first so a file opened on another computer renders the same.

Maps: a map element has a style (`IMapStyle` from the style catalogue), a region (auto-fit to content or
fixed), and layers (land/water, borders, track, inferred legs, markers for photos and places, labels,
scale, attribution). Offline styles draw bundled Natural Earth vectors; tile styles draw cached tiles the
user allowed and bake attribution into the element.

Determinism: same project + templates + renderer version → same bytes for PDF text and vector content and
same raster within a tolerance across platforms. Render tests enforce this.

## 10. Templates

See [TEMPLATES.md](TEMPLATES.md). A template is a folder (or embedded package) with `template.yaml`
(manifest, parameters, slots, bindings) and assets. Kinds: `page`, `slide`, `scene`, `element`, `theme`,
`preset`. The same page template can serve a photo book page and a slide when its slots fit the aspect
ratio; the manifest declares supported kinds and aspect ratios. Built-in templates live in `/templates`
and are embedded at build; user templates live in the user's templates folder; a project embeds the
templates it uses so it opens anywhere.

## 11. Outputs

See [OUTPUTS.md](OUTPUTS.md). v1: PhotoBook (PDF), Slideshow (HTML + in-app), Video (MP4 via ffmpeg).
Adding a format: new project implementing `IOutputFormat`, registered through DI at the composition root,
optionally a `preset` template describing its page sizes and durations.

## 12. Media sources

See [MEDIA_SOURCES.md](MEDIA_SOURCES.md). `IMediaSource` provides enumeration with metadata, thumbnail and
original access, and change detection. v1: Folder and Immich. Sources are capability-based (albums,
search by time, server-side thumbnails).

## 13. Project file and local state

Canonical: the `.jourfin` file ([PROJECT_FORMAT.md](PROJECT_FORMAT.md)). Local, rebuildable: SQLite cache
with thumbnails and metadata per source, recent projects, settings, recovery journal, template index,
tile cache. `JOURFIN_DATA_HOME` redirects local state for development and tests.

Recovery: command journal written beside the local state while a project is dirty; on crash the next start
offers to replay it onto the last saved file.

## 14. MCP and assistants

See [mcp.md](mcp.md). `jourfin --mcp <file.jourfin> [--read-only]` serves one project. If the file is open
in a running Jourfin, the server connects to that instance (local socket/named pipe, token in the local
state folder) and forwards tool calls; the app executes them as commands, so the user sees them at once and
can undo them. Otherwise the server works headless and saves atomically; the app reloads the file if it is
opened later and clean. Tools include a `render_preview` that returns a PNG of a page, so vision-capable
assistants can check their layout.

## 15. Jourfold integration

See [jourfold-integration.md](jourfold-integration.md). Jourfin writes a launcher file into the local app
data and registers `jourfin://` and the `.jourfin` association. Jourfold checks for the launcher file,
shows "Create a photo book, slideshow or video with Jourfin" for a trip, and starts
`jourfin --from-trip <trip folder> [--variant <name>]`. Jourfin never writes into the trip.

## 16. Desktop UI

See [JOURFIN_UX.md](JOURFIN_UX.md). Three stages in one window: Collect (trip, sources, tracks, timeline),
Arrange (storyboard and canvas editor), Produce (outputs). The shell is Jourfold's: sidebar (236) with
lockup, version, project switcher and Ctrl+K | workspace with a two-line header and the bell | inspector
(384); start screen as a project library; About and Settings dialogs in Jourfold's layout. Design system
tokens as Jourfold, Plus Jakarta Sans, deep navy dark theme, Light/Dark/System, Comfortable/Compact density.

Nothing in the UI requires the timeline: a project without trip, times or positions goes through the same
pages, with the Timeline page present but empty and every time- or place-based suggestion absent rather
than faked (JOURFIN_UX.md §1.1).

## 17. i18n, accessibility, platforms, secrets, privacy, logging, DI, errors

As in Jourfold's architecture sections 26 to 32, with these additions:

- The canvas editor exposes every element in the accessibility tree with name, role and position; moving
  and resizing have keyboard commands (arrows, Shift and Ctrl modifiers) and inspector fields.
- Rendered outputs can carry alt text per photo (from the caption) into the HTML slideshow and PDF tags.
- Location privacy: an export option rounds or removes coordinates and hides configured places (home) on
  maps and in metadata.
- Immich credentials, tile provider keys and routing keys go through `ISecretStore`. Nothing of that is
  saved in the project file.
- Logs redact file paths of media and project titles by default in the issue report flow.

## 18. Testing

- Unit and property tests in `Jourfin.Tests` (format round trips, timeline fusion, clock calibration,
  template parameter validation, storyboard generation, command undo/redo).
- Render tests in `Jourfin.RenderTests` compare output against committed references per platform with a
  perceptual tolerance; failures attach a diff image.
- Avalonia headless tests for the canvas editor (select, move, resize, keyboard equivalents), inspector
  binding, undo, and both themes and languages for the main views.
- CLI tests run `jourfin render` on the sample projects.
- Tests need no network, Immich or user fonts. ffmpeg comes from the pinned fallback in CI.

## 19. CI and reproducibility

GitHub Actions on Ubuntu, Windows and macOS: restore (locked), build, format check, tests, render tests,
notices check, package. Pin .NET SDK (`eng/sdk.json`), Avalonia, SkiaSharp, ffmpeg build, Natural Earth
version, fonts (manifest with hashes), schema version. Lock files committed. Icons and brand drawings
generated from canonical SVGs with the Jourfold scripts adapted into `eng/`.

## 20. Packaging

Self-contained builds for win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64, osx-x64, with the same
install scripts approach as Jourfold. Bundled: fonts, built-in templates, map data, pinned ffmpeg
fallback. Linux: tar archive and Debian package (depends on ffmpeg or bundles it; decision in packaging
slice). Windows: Inno Setup installer registering the file association and URL scheme. macOS: signed app
bundle like Jourfold.

## 21. Future directions kept open

These are roadmap items after 1.0. v1 does not build them, but must not make them harder:

- **Mobile companion** (review storyboards, pick photos on the phone): Core, Format, Geo, Templates and
  Rendering have no desktop dependency, so a mobile client is a UI project plus a sync of the project
  file or of serialized commands. Rule: no library below `Jourfin.UI` references Avalonia or desktop APIs;
  platform needs go behind interfaces in Core and implementations in Infrastructure.
- **Collaboration** (two people, one project): the format keeps UUID identity, per-production and
  per-entity files and no positional references, so a three-way merge of two `.jourfin` files is a
  format-level feature later, not a rewrite. Commands are serializable with entity ids, which is also what
  a sync of edits would ship. Rule: never reference an element by index or a page by number in stored data
  or commands.
- **People on photos**: `IPeopleProvider` with implementations for Immich people, Apple Photos people and
  possibly a local recogniser; v1 has only tags.
- Writing results back into a TravelRepo trip as a document, or a TravelRepo extension for tracks.
- Online slideshow sharing from a Git host (static HTML output is already self-contained).
- Relief shading from elevation data and vector tile street maps as further opt-in map styles.

## 22. Implementation rule for AI-generated development

Same as Jourfold section 40: decide autonomously within this document, record deviations in `docs/adr/`,
batch blocking questions, build a coherent vertical slice first, no silent mocks, natural concise UI
language.
