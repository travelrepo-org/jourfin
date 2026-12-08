# Geo: one timeline from tracks, photos and the trip

Jourfin's central promise is that a trip's positions come together: GPS tracks from devices, GPS tags in
photos, and the planned trip with its places and times. From these it builds one timeline, gives every
photo a place even when the camera recorded none, and draws routes that look right. This document
specifies `Jourfin.Geo`.

## 1. Inputs and what they really are

| Input | Time | Position | Reliability |
| --- | --- | --- | --- |
| GPX track point | UTC instant | measured, with optional accuracy | good, but gaps, pauses, GPS drift, indoor noise |
| Photo EXIF | wall-clock time of the camera, often with no zone; sometimes `OffsetTime`; sub-second rarely | GPS tag when the camera or phone had a fix | time may be in the home zone or simply wrong; position may be stale (last fix) |
| Video metadata | creation time, container-dependent, sometimes UTC, sometimes local | occasionally in QuickTime metadata | varies by device |
| TravelRepo schedule item | zoned exact, approximate, window, day part or all-day | place with coordinates, or none | planned, not recorded; a flight's ends are reliable, a free afternoon is not |
| TravelRepo stay | nights at a place | place coordinates | reliable dwell point for nights |
| TravelRepo transport leg | start and end zoned times | from and to places | reliable ends; path between them unknown |
| Manual | user-set | user-set | authoritative |

The first rule: never pretend. Every derived position carries its provenance and an accuracy estimate.

## 2. Time normalization

All reasoning happens on Noda Time `Instant`s. Conversions:

- GPX: already UTC.
- TravelRepo: `ZonedDateTime` from the TravelRepo time model, including flexible times, which become
  intervals (approximate ±, window start/end, day part ranges, all-day = the day in the item's zone).
- Photos: `wall + clock offset → instant`. The clock offset belongs to the camera (make, model, serial),
  not to the photo. Its `basis` is:
  - `calibrated`: computed from overlap (§3),
  - `manual`: the user anchored one photo to a known time or place,
  - `assumed`: the trip's zone at the time of the photo (default when nothing better exists; flagged).

When EXIF carries an explicit offset (`OffsetTimeOriginal`), it is trusted unless the user overrides it. The
offset is kept with the capture time (`taken.offset`), so setting a camera by hand and back again loses nothing.

Photo time confidence: `exact` (seconds known, clock calibrated), `minute`, `hour` (assumed zone,
uncalibrated), `day` (date only), `unknown` (no time; falls out of the timeline and into the "unplaced"
tray).

## 3. Camera clock calibration

For each camera:

1. If photos with GPS tags exist and a track overlaps them in time, find the offset that best aligns the
   photo positions to the track (minimize distance over candidate offsets in whole-hour and 15-minute
   steps, then refine to seconds). Report the residual.
2. Otherwise, if the trip has transport legs with exact times (flights), use photos that match airport
   places by GPS or are obviously at the airport (user confirms) to estimate the offset.
3. Otherwise assume the trip's default zone and flag the camera as `assumed`.
4. The user can anchor any photo: "this was taken at the Fushimi Inari visit" or "this was at 09:14 local"
   sets a manual offset for the whole camera.

A camera whose clock drifts (seconds per day) is handled by a linear offset over the trip when two anchors
exist. The inspector shows for each camera: offset, basis, number of photos, residual.

How it is done (`Jourfin.Geo.Timeline.ClockCalibrator`, T09):

- **From tracks**: photos with their own fix are compared with what tracks *measured* (never interpolated or
  inferred stretches). The camera's UTC offset is searched in quarter hours from −14 to +14 hours, then in
  minutes, then in seconds; the score is the mean distance with misses capped at 5 km. It counts when at least
  two photos match (or the only one) and the median distance is under 1 km. The residual is the median of
  each photo's own best shift.
- **From journeys**: a photo within 3 km of a flight's departure airport was taken in the four hours before
  the departure, one at the arrival airport in the four hours after. The quarter hour that agrees with all of
  them wins; of several, the one nearest the place's own offset.
- **Assumed**: the trip's zone on that day (the night's stay, else the day's items, else the stay of the night
  before, as on the day of leaving, else the trip's zone),
  per photo, so a camera set to local time follows the trip's zones. Without a trip on that day the photo
  has no instant and falls out of the timeline; that is a normal result.
- **Anchors**: "taken at 09:14" gives the instant; "taken during this visit" moves the time the photo would
  otherwise have into the item's span as little as possible. One anchor gives the offset, two or more a
  line between the earliest and the latest.

A calibrated or anchored clock has a **reference** wall time: the camera ran on one UTC offset (a camera does
not change for daylight saving time), so a camera left on summer time is corrected on both sides of the
change. An assumed clock has none and follows the zone. The clock is written as "add this to the wall time to
get the local time in this zone" at the reference, which is what people set on a camera.

Tests: a camera set to Europe/Berlin photographing in Asia/Tokyo; a camera that stayed on summer time
across the end of DST; a phone with correct offsets alongside a camera without.

## 4. Recordings and tracks

Recordings (GPX, FIT, TCX, KML, GeoJSON, Google location history) are imported unchanged. What fusion and
maps use is a **track**: a recipe of recording ranges, drawn lines, photo paths and legs, with filters for
spikes, smoothing, simplification, pauses and elevation. The track editor, the model and the filters are in
[TRACKS.md](TRACKS.md). Cleaning is non-destructive: it is a filter of the track, and the recording and its
original asset stay as they were. A recording that no track uses does not take part in fusion.

## 5. Fusion: the trip path

The trip path is a function `position(t)` with provenance, built in layers:

1. **Measured**: inside a recorded section of a built track (TRACKS.md §3.6), interpolate linearly between neighboring points
   (geodesic interpolation for long gaps). Provenance `measured`; accuracy from the device or 10 m.
2. **Interpolated**: between the end of one segment and the start of the next within the same
   track or across tracks when the gap is short (default < 2 hours and < 50 km): straight geodesic.
   Provenance `interpolated`; accuracy grows with gap length. Drawn parts of a track keep `manual`, legs
   `inferred`, connecting lines `interpolated`; a trimmed pause or cut range is a gap, not a place.
3. **Inferred from the trip**: where no track covers `t`:
   - inside a transport leg: along the leg's path (great-circle arc for flights, straight or routed line
     for ground transport) proportionally to time; provenance `inferred`,
   - inside a scheduled item with a place: at that place; provenance `inferred`, accuracy = place radius
     (default 300 m, larger for areas),
   - during a night: at the stay's place,
   - otherwise: the nearest known positions before and after, if the gap is short; else unknown.
4. **Manual** anchors override everything at their time.

The result is a list of `PathSegment`s with provenance, used by maps (drawn differently per provenance)
and by media placement.

In `Jourfin.Geo.Timeline.TripPath` the order is: a manual anchor within two minutes; inside a section of a
built track between the two points around the moment, unless the later one leads in across a gap (a cut, a
missing piece), which is a gap and not a place; then interpolation along the geodesic between the last known
point before and the first after when the gap is under 2 hours and 50 km; then the trip (journey, scheduled
item with a place, night at a stay from 20:00 to 08:00). A trimmed pause keeps its start and end at the
pause's place with their real times, so a photo taken during it lands there, measured.

**Fusion runs after every change** that touches what it reads (media times and fixes, positions set by hand,
clocks, tracks, recordings, trip snapshots), as `CommandBus.Follow`: one `UpdateFusion` command in the same
undo step as the change, so undo takes both back and an assistant's change is fused the same way. It is
idempotent, and tracks read only what photos give by themselves (their own fix or a position set by hand),
so what fusion derives never changes a track.

## 6. Media placement

For each media item with a usable instant:

1. If it has its own GPS tag and the tag is plausible (within accuracy of the path, or no path to check
   against), use it: `measured`.
2. Else sample `position(t)`; take its provenance and accuracy.
3. If `position(t)` is unknown, look at neighbors: photos from the same camera within ±N minutes that
   have positions; if they agree within a radius, use the centroid as `inferred` with that radius.
4. Else the item is unplaced. It still has a time and lands in a chapter by time.

Users can drag a photo onto the map or onto a place to set a `manual` position; they can also apply a
position to a whole burst or to all photos of a time range.

Details (`MediaPlacer`, T09): a fix counts as stale when the tracks measured the trip more than 2 km (or ten
times the fix's accuracy) away at that moment; the photo then takes the track's place and keeps its own fix
aside (`gps` in the format), and the bell names it, so "Use its own GPS position" is one click. Neighbours
are photos of the same camera within 30 minutes that lie within 1 km of their centre. A photo placed on a
journey's arc (inferred with an accuracy of a kilometre or more) is not drawn as a marker by default. A
position set by hand is never replaced by fusion; clearing it goes back to the fix or to the path.

Tests: photo with GPS but a clock 9 hours off (must be caught by calibration, not placed in the sea);
photo without GPS during a flight (placed on the arc, inferred, not drawn as a marker by default);
photo without GPS and without any track (placed at the scheduled place).

## 7. Chapters

With trips: fusion and chapters run per linked trip over that trip's dates; media outside every trip's
dates falls into trip-less chapters by clustering. One chapter per trip day by default, in the trip's zone; the user can merge days into a
chapter (Kyoto, 3 days) or split a day. Each chapter gets the media whose instant falls in its days, the
path segments of those days, and the places visited.

Without a trip: chapters come from time and location clustering (gap > 6 hours or jump > 50 km starts a
new chapter), then from day boundaries in the inferred zone (from GPS or user choice). Titles are
suggested from the bundled offline gazetteer (`IGazetteer`: countries, regions and populated places from
Natural Earth, a few MB), for example "Kyoto, 3 days"; an opt-in online geocoder can refine them to
districts and landmarks. Like every derived value, chapters, their boundaries and titles are suggestions:
the user and an assistant can merge, split, rename and move photos, and those edits survive a rebuild.

Without times or positions (scans, screenshots, a camera without a clock, a project that is not a trip):
there is no fusion to run and no clustering to suggest. Media keeps `TimeBasis.unknown`, chapters are
whatever the user names, order within a chapter is by hand or by file name, and the gazetteer is not
asked. The Geo library reports "nothing to place" as a normal result, not an error, so Arrange and
Produce never wait on it. The moment times or positions appear for some media, fusion runs for those and
leaves the rest alone.

## 8. Map rendering model

A map element renders layers in a style. Styles are declarative files (`templates/maps/*.yaml`) that set
colors, strokes and which layers draw; see TEMPLATES.md §7. Built-in styles:

| Style | Description | Data | Offline |
| --- | --- | --- | --- |
| `outline` | country outlines, coastlines, the route; nothing else | Natural Earth 1:10m / 1:50m | yes |
| `minimal` | only the route and markers on a flat background; no land | none | yes |
| `terrain-soft` | land, water, lakes, rivers, major roads where available, soft colors | Natural Earth | yes |
| `night` | dark water, light route, glowing markers; for videos | Natural Earth | yes |
| `street` | detailed street map for outputs, drawn by Jourfin from vector tiles, crisp at print resolution | OpenFreeMap vector tiles, opt-in | no |
| `editing` | background of the editors (track editor, Timeline, Map page), never in outputs | OpenStreetMap raster tiles, as in Jourfold, opt-in | no |
| `relief` | terrain-soft with hill shading | elevation data from an opt-in DEM service or a bundled coarse raster | partly (later) |

`street`, `editing` and `relief` are opt-in and say what is sent (OPEN_QUESTIONS #48):

- **In outputs** (book, calendar, slideshow, video) the only online map is OpenFreeMap: free, without a key,
  allowed in applications and in print with the attribution "OpenFreeMap © OpenMapTiles Data from
  OpenStreetMap". It serves vector tiles, which Jourfin draws itself with SkiaSharp from a subset of the
  MapLibre style language, so maps stay sharp at any print size. Providers sit behind `IMapTileProvider`
  (vector or raster, URL, attribution, terms, whether printed use is allowed), so more can be added later
  without renderer changes; a provider is offered for outputs only when its terms allow printed use.
- **In editors** the background is OpenStreetMap's raster tiles, used as Jourfold uses them: a User-Agent
  naming Jourfin with its version and repository, at most two requests at once, nothing requested for tiles
  that scrolled away, caching as the server's `Cache-Control` allows with conditional renewal, no download
  for offline use, a cache capped at 250 MB. The tile server is a setting, so Jourfold and Jourfin can move
  to another server together. Editor tiles never appear in an output.
- **How it is built (0.2).** Tile servers are templates of `kind: map-tiles` (`templates/maps/tiles/`), read as
  `IMapTileProvider` (in `Jourfin.Core.Abstractions`, so templates, geo and rendering share it). The `editing` style
  names its provider and `outputs: false`; a page's map element refuses it (`map.editor-only-style`). The renderer
  draws tiles only from an `IMapTileSource` the caller passes, and only the editors pass one, so an output has no
  way to contain them. The online map is off until the person turns it on, from the background menu of a map view
  or in Settings → Privacy, after a question that names the server and says that only the area on screen is sent;
  Settings → Privacy shows the cache and clears it, Settings → Advanced sets the server. The tile client is
  `Jourfin.Infrastructure.MapTiles`, a copy of Jourfold's kept in step.
- `relief` is a roadmap item; satellite imagery can come later through the same interface.

Projection: Web Mercator for regional maps; an equal-area or orthographic globe style for whole-trip
world maps (a flight from Frankfurt to Auckland on Mercator is ugly). Styles declare which projections
they support.

Layers: `land`, `water`, `borders`, `places`, `labels`, `graticule`, `track` (measured), `path_inferred`
(dashed by default), `legs` (arcs), `media_markers` (photos as dots or small thumbnails), `day_labels`,
`elevation_profile` (companion element), `scale`, `north`, `attribution`.

Provenance is visible: measured track solid, interpolated dotted, inferred dashed; markers for inferred
positions use an open shape. Styles may change the exact look but must keep a visible distinction
unless the user explicitly chooses "hide provenance" for a final render.

Region: `auto` fits all content of the chapter or production with padding; `fixed` bounds; or
`follow` for videos (the camera follows the path). Besides the top view a map can be **tilted** (2.5D): the
map as a plane in perspective with the track lifted by its elevation and a curtain to the ground, with a
fixed camera in static outputs and keyframes (orbit, fly-along) in slideshows and videos (TRACKS.md §5.3).

The `editing` background arrives with the track editor in 0.2; the `street` style for outputs arrives with
the first map elements on pages in 0.3; both opt-in as described above. Labels are placed with a simple collision avoidance.

As built in 0.3 (T10): `street` is `templates/maps/street` with a `vector:` list (TEMPLATES.md §7) drawn by
`MapRenderer` from Mapbox Vector Tiles (`Jourfin.Geo.VectorTile`, its own small reader) in the OpenMapTiles
schema: woods, parks, built-up land, water, rivers, buildings, paths, roads with casings, railways, ferries,
borders, and names in the map's language (else in Latin letters). Detail follows the map's area, not the output's
resolution, so screen and print show the same streets. Tiles come only from the local cache
(`<data>/cache/vector-tiles/openfreemap`, never the project). `Jourfin.Infrastructure.OutputTiles` fetches them
when online maps for outputs are on (Settings → Privacy, or the question when a map is set to the street
style, which names the server and says only the map's area is sent): the export fetches the tiles of the
street maps on the production's pages, two at a time with Jourfin's User-Agent, after reading OpenFreeMap's
TileJSON for the current tile set; the editor canvas fetches those of the open production. Diagnostics:
`map.tiles-missing` (switch off: the map prints without streets), `map.tiles-to-fetch` (how many, from where),
`map.tiles-failed`, `map.attribution-covered` (another element over the map's bottom right). The headless MCP
server has no tiles: there street maps print without streets.

Attribution: tile styles bake the provider's attribution into the map element and the output lists all
providers used. Natural Earth is public domain and needs none, but the about box names it.

## 9. Data bundled

`mapdata/build.py` builds `mapdata/naturalearth.jfmap` (about 7.6 MB, committed) from Natural Earth 5.1.2:
land at 1:110m, 1:50m and 1:10m; coastlines, land borders, lakes and rivers at 1:50m and 1:10m; admin-1 region
lines and populated places (with names in English and German, country and time zone, for the later gazetteer)
at 1:10m; and countries at 1:50m with label points. Every source file is pinned by SHA-256; the output is
deterministic, and CI checks that the committed file is what the script makes. Polygons are simplified per
scale and cut into grid cells (5° at 1:10m) and lines into pieces of at most 256 points, so a map of a city
reads only the cells it shows; cell edges are never stroked, which is why coastlines are a layer of their own.
The format is a small varint encoding (ADR-004). Time zone boundaries are not needed: zones come from the trip,
the gazetteer or the user. `Jourfin.Geo.MapData` reads it from an embedded resource on first use.

## 10. Routing

Ground legs without a track draw a straight line by default. With an opt-in routing provider (OSRM-
compatible, Valhalla, or OpenRouteService with a user key), Jourfin can fetch a road or rail path and cache
it in the project as an `inferred` path with `source: routed`. Nothing is requested without the opt-in,
and the request contains only the two endpoints.

## 11. Elevation and statistics

From built tracks: distance, ascent, descent, max altitude, moving time with pauses as decided; the
elevation profile element draws them by distance or by time (TRACKS.md §5.2). Per chapter and per trip: kilometres by kind (flight, train, car, on foot, inferred vs measured),
countries visited (from Natural Earth polygons), nights per place, number of photos. These feed the
`statistics` element and the trip summary template.

## 12. Privacy

`privacy.hide_places` removes places from maps, markers and exported metadata. `round_coordinates_to_m`
rounds every position in outputs. The export dialog offers "Remove location metadata from photos", which
strips GPS from embedded images in the PDF and slideshow. Home detection is not automatic; the user marks
places.

## 13. Public API sketch

```csharp
namespace Jourfin.Geo;

public interface ITrackBuilder
{
    BuiltTrack Build(Track recipe, IReadOnlyDictionary<Id<Recording>, Recording> recordings,
                     IReadOnlyList<MediaItem> media, TripSnapshot? trip, TrackBuildOptions options);
}

public interface IRecordingReader      // one per format: gpx, fit, tcx, kml, geojson, google-history
{
    bool CanRead(string fileName, ReadOnlySpan<byte> head);
    Task<IReadOnlyList<Recording>> ReadAsync(Stream file, RecordingImportOptions options, CancellationToken ct);
}

public interface ITripPathBuilder
{
    TripPath Build(IReadOnlyList<BuiltTrack> tracks, TripSnapshot? trip, IReadOnlyList<ClockOffset> clocks,
                   IReadOnlyList<ManualAnchor> anchors, FusionOptions options);
}

public interface IMediaPlacer
{
    IReadOnlyList<PlacedMedia> Place(IReadOnlyList<MediaItem> media, TripPath path, PlacementOptions options);
}

public interface IClockCalibrator
{
    ClockEstimate Estimate(CameraId camera, IReadOnlyList<MediaItem> media, IReadOnlyList<Track> tracks,
                           TripSnapshot? trip);
}

public sealed record TimelinePosition(double Latitude, double Longitude, double? Altitude,
                                      Provenance Provenance, double AccuracyMetres, EntityId? From);

public enum Provenance { Measured, Interpolated, Inferred, Manual }
```

All operations are pure and deterministic given their inputs, so they are property-testable:
`Place` never changes provenance from inferred to measured; `Build` with no tracks and no trip returns an
empty path; interpolation between two points stays on the geodesic within tolerance; calibration with a
known injected offset recovers it within one second. Track building has its own properties (TRACKS.md §10).
