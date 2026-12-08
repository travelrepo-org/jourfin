# Tracks: recordings, the track editor, profiles and views

A route is rarely recorded the way it should be shown. A phone logger may start a new file every minute. A
watch may run on through lunch and the bus ride home. A recording may start twenty minutes late, and a flight
is never recorded at all. Jourfin keeps every recording as it was. A **track** is what the person makes from
those recordings, photos and drawn lines. Every map, elevation profile and animation in an output shows a track.

This document specifies the model, the import, the editor and the views. GEO.md places tracks in the timeline,
PROJECT_FORMAT.md §3.3 stores them, and OUTPUTS.md and TEMPLATES.md use them.

## 1. Words

| Word | Meaning | In code and format |
| --- | --- | --- |
| Recording | One imported track or log, unchanged: points with time, position and maybe elevation, from a file. Its original is kept as an asset. | `Recording`, `document/recordings/<id>.yaml` |
| Track | A named route made of parts and filters; what views show. | `Track`, `document/tracks/<id>.yaml` |
| Part | One piece of a track: a range of a recording, a path through photos, a drawn line or a leg such as a flight. | `TrackPart` |
| Filter | A step applied to the whole track: remove spikes, smooth, simplify, pauses, elevation fixes. | `TrackFilter` |
| Built track | The result: sections of points with provenance, distances and pauses. It is derived, deterministic and cached, never edited directly. | `BuiltTrack` |

The interface says "track" and "recording" (German: "Track", "Aufzeichnung"). "Part" and "filter" appear only
in the editor.

## 2. Import

### 2.1 Formats

| Format | Read | Notes |
| --- | --- | --- |
| GPX 1.0 / 1.1 | tracks, segments, routes (`rte`), waypoints | Waypoints become optional markers. Garmin and Cluetrust extensions give heart rate and temperature, kept as point extras. |
| FIT | `file_id` for the device, `record` messages (time, position, altitude or enhanced altitude) | A managed decoder of our own for the documented record layout. It covers what Jourfin uses and leaves the FIT SDK's licence out of the package. |
| TCX | `Trackpoint` (time, position, altitude) per lap | |
| KML / KMZ | `gx:Track` (with times), `LineString` (without), placemarks as markers | KMZ is a ZIP holding a KML. |
| GeoJSON | `LineString` and `MultiLineString` features; times from a `coordTimes` property when present | Usually drawn routes without time. |
| Dawarich export | The ZIP [Dawarich](https://dawarich.app) writes: its JSON is a GeoJSON `FeatureCollection` of `Point` features (`[lon, lat]`) with a `timestamp` and, when present, `altitude`, `velocity` and accuracy in the properties, ordered by time; or a GPX | Dawarich's documentation calls the JSON "OwnTracks format", but its export code writes GeoJSON, so both shapes are recognised by their content. Like Google history it can span years: the import asks for the time range first and stores only that range (§2.3). |
| OwnTracks JSON | Location records (`_type: location`) with `lat`, `lon`, `tst` (Unix time), and `alt`, `acc`, `vel` when present; as a JSON array, an object with a list of locations, one JSON object per line, or OwnTracks Recorder `.rec` lines (`time` tab `*` tab JSON) | From the OwnTracks Recorder and tools that use its format. Long files use the range dialog of §2.3. Records of other types (`waypoint`, `transition`) are skipped. |
| Google location history | The older Takeout export (`Records.json`, and `Semantic Location History/<year>/<month>.json`) and the newer export from the phone (`Timeline.json` or `location-history.json`, with `semanticSegments`, `timelinePath` and `rawSignals`) | See §2.3. |

Positions without time become a recording without time (§3.4). Elevation is optional everywhere. A file with
several tracks or segments becomes one recording with segments; the editor can split them. Unknown elements
and extensions stay in the original asset; the recording keeps only what Jourfin uses.

### 2.2 Many files at once

Dropping files onto the Tracks page, into a track or into the editor imports them all. A recording knows its
device from the file's metadata (GPX `creator`, FIT `file_id`), which later helps match it to a camera.

When several dropped files come from the same device and follow each other in time, for example sixty
one-minute files of a walk through Nara, the import suggests **one track** with the recordings in time order,
each one's end joined to the next one's start ("Join 60 recordings into one track?"). Gaps up to a threshold
(default 2 minutes) join directly; a longer gap becomes a connecting line marked interpolated (§3.3). The person
can accept, change the order, or keep separate tracks. The suggestion follows the rule for everything Jourfin
derives: it can be overridden and the override survives.

### 2.3 Long histories: Google, Dawarich, OwnTracks

The history often spans years, and so do a Dawarich export and an OwnTracks Recorder file; all three are imported this way. and other people's travels may be mixed in. The import therefore:

- asks for the **time range** first. It suggests the linked trip's dates, the chapter's days or the span of the
  selected photos, and shows a map preview of only that range. A day is the day where the trip was: from
  midnight to midnight in the zone of that day's stay (else of its schedule items, else of the night before,
  else the trip's zone; outside every trip the first trip's zone, else this computer's), so on a trip from Tokyo
  on to Vancouver a day in Vancouver is cut in Vancouver, and the whole trip runs from midnight of its first
  day in Tokyo to midnight after its last day in Vancouver. Files of two days or less are imported whole;
- stores **only that range** in the project, as a GPX the import writes (the recording's original). The file
  that was read is never copied into the project and never kept in the cache. The recording notes the source
  file's name and the range;
- uses `timelinePath` and `rawSignals` points where present, else the visits and activities of the semantic
  segments. Activities (walking, in a vehicle, flying, by ferry) become **suggested parts** with their kind,
  so a flight in the history becomes a leg (§3.2) rather than a straight line through the points recorded on
  board;
- reads the file locally and sends nothing anywhere.

### 2.4 Recordings attached to the trip

A file in one of the formats above that is attached to a schedule item of a linked trip, such as a GPX on the
hike to Kegon Falls or a FIT on the train to Nikko, is read when the trip is linked and on every "Updated from
trip" (jourfold-integration.md §4a), without a separate import. Jourfin reads the trip and never writes into it.

- Each such file becomes a recording that remembers where it came from (`from_trip: {trip, item, file}`).
- Each schedule item with recordings gets **one track**, named after the item. Its kind comes from the item:
  the transport type for journeys, such as a ferry or a train; the category otherwise, so nature or sightseeing
  becomes a walk. Its chapter is the item's day. Several files on one item join as in §2.2, in time order.
- The track is a **suggestion from the trip** (`by: trip`), like everything Jourfin derives. The person's edits
  to it survive every later update. A deleted track stays deleted: the trip item goes on a list of declined
  suggestions, and updates do not bring it back. "Make a track again" in the item's menu undoes that.
- A file that changes in the trip becomes a new recording; the track asks once whether to switch to it, so edits
  made on the old one are not silently lost. A file removed from the trip leaves its recording in the project
  (the project is canonical) and marks it "no longer in the trip".
- A file attached to the trip itself, or to a day, rather than to an item becomes a recording without a track,
  under "Recordings not in a track".

### 2.5 Duplicates

- **The same file twice**, by hand and as a trip attachment, or imported again: recordings are identified by the
  content hash of their original, so the second one is recognised and nothing is added. The existing recording
  gains the second origin (both the item and the import are remembered).
- **The same way recorded twice**: the same walk as GPX and as FIT, a watch and a phone at the same time, or
  Google location history over a watch's recording. When two recordings overlap in time by at least 80 % and
  their positions at the same moments lie within 30 m (median), Jourfin says "looks like the same as …" and
  suggests keeping one: the more precise one, by recorded accuracy, then elevation present, then point density.
  The other is not deleted. It stays in the project and shows faintly in the editor as a reference, and the
  person can swap them in one step. A track built from both keeps only the chosen one in that time range.
- **Google location history** always gives way to a real recording of the same time: where both exist, its
  points are only a reference and never part of a suggested track.
- Partly overlapping recordings, such as a phone that ran on after the watch stopped, are not duplicates. The
  track can use both, one after the other (§3.3).

## 3. The track model

A track is a recipe: an ordered list of parts, how they are joined, and filters. Building it is a pure function
of the recipe, the recordings, the media positions and the map data (`ITrackBuilder` in `Jourfin.Geo`). The
recipe is canonical and saved; the built track is a cache. Nothing in a recording changes when a track is
edited, so every edit can be undone, also in a later session, by changing the recipe.

### 3.1 Recording parts

```yaml
- id: ...
  type: recording
  recording: <recording id>
  keep: {from: 2027-04-05T00:40:00Z, to: 2027-04-05T05:10:00Z}   # optional: trim start and end
  cut:                                                            # optional: ranges taken out
    - {from: 2027-04-05T02:55:00Z, to: 2027-04-05T03:50:00Z}
  points:                                                         # optional: single points moved or removed
    - {time: 2027-04-05T01:12:07Z, move_to: [36.71921, 139.49812]}
    - {time: 2027-04-05T01:12:31Z, remove: true}
  segments: [0, 2]                                                # optional: which segments of the file
  kind: hike
```

Points of a recording are addressed by their **time**, never by an index, so an edit survives a re-import of the
same file and a merge (AGENTS.md, "Keeping the future open"). A recording without time is addressed by distance
along it (`at_m`). A cut leaves two sections; how they connect follows the part's join (§3.3).

Example: on the hike to Kegon Falls near Nikko the watch ran on through lunch in a restaurant and on the bus
back. `cut` takes out the lunch and `keep.to` ends the track at the bus stop.

### 3.2 Other parts

- **Drawn**: waypoints the person clicks on the map, each optionally with a time and an elevation. A waypoint
  can **snap** to a photo's position (its time comes along) or to a point of a recording. This retraces what
  was not recorded. Example: the recording at Fushimi Inari Taisha starts at the third gate; a drawn part goes
  from Inari station past the two photos taken on the way to the first recorded point. Between waypoints the
  line is straight, or follows a road or path when routing is turned on (opt-in, GEO.md §10). Provenance `manual`.
- **Photos**: a path through the positions of the photos a selector picks (chapter, days and times, camera,
  source, tag, or a hand-picked list), in time order. Only photos with a measured or manual position count. The
  points between them are interpolated. Useful when there is no recording at all: a day in Kyoto told by the
  phone's photos.
- **Leg**: two ends, each a place from a linked trip, a photo position or a clicked point; a **shape**
  (`great_circle` for flights, `arc` (a raised curve that reads as a flight on flat maps), `straight`, or `routed`
  with opt-in routing); a **kind** (flight, train, car, bus, ferry, walk, bike, other); and optional start and end
  times. Examples: a flight from Frankfurt to Tokyo, the ferry from Picton to Wellington. A transport leg of a
  linked trip offers itself as a leg part with its times. Provenance `inferred`.

Each part has a **kind** (hike, walk, run, bike, car, bus, train, ferry, flight, other). The kind chooses the
default line style and the symbol in animations, and the speed limit of the spike filter.

### 3.3 Order and joins

Parts are in the order the person gives. "Sort by time" is a one-click suggestion and the default for imported
recordings. Between two parts the **join** is one of:

- `direct`: the next part starts where this one ends. A gap in time longer than three times the recording's own
  interval between points (at least 30 seconds, at most 2 minutes) is drawn as interpolated, so a missing
  one-minute file shows as a dotted connector while a file that starts a few seconds late joins without a seam;
- `line`: a straight connecting line, provenance `interpolated`;
- `gap`: nothing is drawn in between. The track has two sections; an animation jumps or fades.

### 3.4 Filters

Applied to the whole track in this order. Each has an on/off switch and parameters. What a filter finds, such
as spikes or pauses, is shown as suggestions the person can accept or reject one by one.

1. **Spikes**: points that imply an impossible speed for the part's kind (on foot more than 30 km/h, on land more
   than 300 km/h; flights are exempt) are dropped.
2. **Smooth** (off, light, medium, strong): a distance-aware Gaussian over positions; it never moves endpoints,
   cut edges or snapped waypoints.
3. **Simplify**: Ramer–Douglas–Peucker with a tolerance in metres, for drawing; times stay on the kept points.
4. **Pauses**: stops longer than a threshold (default 3 minutes within a radius of 25 m) are detected and listed
   with their place and duration. Each pause is `keep` (shown as a dwell), `collapse` (one point, still counted in
   time) or `trim` (taken out of the time axis: profiles by time, animations and moving time skip it). Lunch at
   the restaurant on the way to Kegon Falls is a pause to trim.
5. **Elevation**: smooth (light by default for barometric data), fill gaps by interpolation, an offset (a known
   height at a point, such as the falls' viewing platform, shifts the whole part), and later heights from an
   elevation model (opt-in, §7).

### 3.5 Time and no time

Recording parts and photo parts have time. Drawn parts and legs have it only when the person gives it. A track
can be **timed**, **partly timed** or **untimed**. Everything works without time: maps draw the line, profiles use
distance, animations pace by distance. Whatever needs time (a profile over time, the timeline, placing photos)
says so in one line and steps aside (AGENTS.md, "Time and place are optional too"). A fully made-up track,
such as a flight drawn for a cover page, is an ordinary track with one leg.

### 3.6 The built track

`BuiltTrack` has sections of points `(time?, latitude, longitude, elevation?, provenance, part id)`, the
pauses with their decisions, and statistics per part and in total: distance, moving time, total time, ascent,
descent, highest and lowest point, speed. It is cached by a hash of the recipe and its inputs. Provenance from
GEO.md stays visible in every view: measured solid, interpolated dotted, inferred dashed, manual like measured
but marked in the editor. A style may hide the difference only when the person chooses it.

### 3.7 Tracks and the timeline

Fusion (GEO.md §5) reads **tracks**, not recordings: a lunch cut out of a track no longer places photos in
the restaurant, and a retraced start gives the photos on the way a position. Each recording gets a track of its
own when it is imported, unless the import joined it into another (§2.2). Tracks belong to chapters by time,
or by hand when they have none.

## 4. The editor

Collect → **Tracks** lists the tracks, with each one's kind, time span, distance, ascent and a small map, and
the recordings not used by any track. Opening a track opens the editor in the workspace. The inspector shows
the selected part, filter or pause.

```text
┌ Parts ─────────────┐┌ Map ────────────────────────────────────────────┐
│ ▣ Kegon walk  rec  ││  background: Outline ▾ · Online (opt-in) ▾       │
│   ✂ lunch cut      ││  ── recorded  ┄┄ drawn  ╌╌ leg  ● photo           │
│ ▣ Bus back    rec  ││                                                  │
│ ✎ To the falls     ││          (map, track, photos as thumbnails)      │
│ + Add …            │└──────────────────────────────────────────────────┘
│ Filters            │┌ Profile ── elevation ▾ by distance ▾ ───────────┐
│ ☑ Spikes ☑ Smooth  ││  ▁▂▃▅▆▇▆▅▃▂ ▏selection▕ ▂▃▄  · photos · pauses   │
│ ☑ Pauses (3)       │└──────────────────────────────────────────────────┘
└────────────────────┘ Photos: chapter Nikko ▾ · with GPS · 24 shown
```

- **Map**: the offline `outline` or `minimal` style, or an online style the person turns on (§7). The track is
  drawn per part with provenance; recordings that are not used are shown faintly as reference lines; photos with
  positions appear as thumbnails, chosen by **selectors** (chapter, days, camera, source, tag, "used in this
  output").
- **Profile** under the map: elevation or speed, by time or by distance, with pauses and photos marked. A range
  selected in the profile is selected on the map and the other way round.
- **Tools**:
  - select a range;
  - cut out, keep only, split the track here;
  - join with another track;
  - draw (click waypoints, snap to photos and recordings);
  - add a leg;
  - move or remove a point;
  - reverse a part;
  - sort parts by time.
- **Add**: drop files, pick recordings, a photo path from the current selector, a drawn part, a leg (from a trip's
  transport, from place to place, from click to click).
- **Statistics** in the inspector: distance, times, ascent and descent, per part and in total.
- Every action is a command (§8): undoable, visible in the bell's history and available to an assistant. The
  canvas has keyboard equivalents: in the profile ←/→ move the end of the range, Ctrl+←/→ its start,
  Shift+←/→ both, Home and End go to the ends and Escape clears it; on the map the arrow keys move the map
  under a crosshair and Space places a point there (Alt+Space without snapping), so drawing, legs and moving
  or removing points need no mouse. Tools have keys: C cut out, K keep only, S split, P trim the pause in the
  range, D draw, L leg, M move a point, X remove a point, V select; Enter finishes a drawing, Escape goes back
  to selecting. In the parts list Alt+↑/↓ moves a part; dragging a part onto another puts it before that one.
  A rebuild of the window keeps the focus where it was. In a window narrower than 1,500 pixels the sidebar
  shows icons only while the editor is open.
- Two clicks on the track select the stretch between them on the map as well; the map's photos can be a way
  of their own ("A way along the photos shown"): a chapter, camera or day as a selector that follows the
  photos, any other choice as the photos themselves. Leg ends clicked near a trip's place or a photo become
  that place or photo.
- From elsewhere: a photo's inspector offers "Show on the track" when a track spans its time (the stretch
  around it is selected), a trip on the Trips page lists the items that have a track, and each track on the
  Tracks page opens the editor. The parts list and the selection are announced with the keyboard focus. Screen readers hear the parts list, the selected range ("from 1.2 km to
  3.8 km, 2.6 km, 41 minutes") and the statistics. State is never shown by colour alone: provenance also changes
  the line pattern.

## 5. Views in outputs

One track, three ways to show it, all drawn by `Jourfin.Rendering` (no second engine).

### 5.1 Route on a map (`map` element)

The map element gets `tracks:` (ids; default: the chapter's tracks), a style per track (colour, width, dash;
default from the theme and the part's kind), start and end markers, photo markers and pause markers. Region,
style and layers as in GEO.md §8.

### 5.2 Elevation profile (`elevation_profile` element)

```yaml
type: elevation_profile
tracks: [<track id>]
x: distance              # distance | time
pauses: trim             # with x: time: keep | trim
y: {from: auto, to: auto, exaggeration: 1.0}   # metres; a fitted range is at least 200 m ÷ exaggeration
units: metric            # metric | imperial
fill: "@track-soft"
line: {stroke: "@track", width_pt: 1.4}
markers: [highest, photos, pauses]    # optional
labels: [start, end, highest]         # start and end: a trip place within 1 km, else the distance or time
```

A track shown by its id on a page cannot be removed or joined away (`track.in-use`) until the page lets go of it;
an empty `tracks` shows the page's chapter's tracks and holds none.

Without elevation in a track the element says so (a diagnostic and an empty state in the editor) and draws
nothing invented. With `x: time` and an untimed track it falls back to distance with a diagnostic. In
slideshows and videos a **cursor** runs along the profile in step with the route animation on the same page.

### 5.3 Tilted view (`view: tilted` on a map element)

A 2.5D view: the map lies as a tilted plane; the track floats above it at its elevation (exaggerated, default
×3) with a **curtain**, a translucent band down to the ground, so climbs read at a glance.

```yaml
view:
  mode: tilted            # top (default) | tilted
  bearing: 35             # degrees, the direction the camera looks
  pitch: 55               # 0 = straight down, up to 75
  fit: track              # track | region
  lift: 3.0               # elevation exaggeration; 0 = flat on the map
  curtain: true
  keyframes:              # slideshow and video: an orbit or a fly-along
    - {at: 0.0, bearing: 35, pitch: 55, zoom: 1.0}
    - {at: 1.0, bearing: 215, pitch: 60, zoom: 1.2, easing: ease-in-out}
```

Static outputs use the fixed camera. Slideshows and videos move it by keyframes, the same mechanism as moving
360° views; built-in motion patterns are `orbit` (once around the track), `fly-along` (the camera follows the
head of the route animation) and `reveal` (from top-down to tilted). There is no terrain under the plane in this
version (OPEN_QUESTIONS #44); the plane shows the chosen map style.

Rendering: the ordinary map renderer draws the plane under a projective matrix, and the track is projected point by
point with the same camera. Curtain quads and the line are drawn far to near; labels and markers stay upright and
keep their screen size.

As built in 0.3 (T10, `Jourfin.Rendering.Pages.TiltedMap`): the plane is drawn as geometry under the matrix, not as
a texture, so a PDF keeps it, the curtain and the line as vectors (Skia transforms paths under perspective). The
plane is 2.4 times the frame, the camera at 1.6 frame sizes; the lowest point of the track lies on the ground and
the rest is lifted by its elevation above it × `lift`. Recorded parts are solid, the rest dashed; photos are
upright dots on the ground, open where their position is not measured. Place names are not drawn on a tilted map
yet. The inspector has the switch, the direction, the tilt, the lift and the curtain.

### 5.4 Animation (slideshows and videos)

`animate` on a map element (top or tilted):

```yaml
animate:
  kind: draw_track
  tracks: [<track id>]    # default: all tracks on the element
  pacing: time            # time (pauses as decided, trimmed ones skipped) | distance (even speed)
  duration: PT8S
  trail: {style: dashed, stroke: "#C0392B", width_pt: 2.2}   # the "old adventure film" look is a theme preset
  head:
    symbol: plane         # dot | plane | car | bus | train | ship | walker | bike | camera | image
    image: null           # a media item or an SVG/PNG asset when symbol is image
    size_pt: 14
    rotate: along_path    # along_path | upright
  camera: follow          # fixed | follow | grow (the region grows with the drawn line)
  photos: pop             # none | pop (thumbnails appear as the head passes their position)
```

A leg drawn as an arc animates along the arc; a `gap` join makes the head fade out and in. The elevation profile
cursor (§5.2) and the route head share the page time. The default symbol comes from the part's kind, and changes
where the kind changes (a walker, then a ferry from Picton to Wellington).

## 6. Statistics and text

Track statistics feed bindings (`{{track.distance}}`, `{{track.ascent}}`, `{{track.moving_time}}`) and the
`statistics` element. Units follow the project language unless set. Values are formatted, never invented: a
binding without data is empty, and its template falls back as TEMPLATES.md §10 requires.

## 7. Maps and data from outside

- The editor's background can be **OpenStreetMap** (the `editing` style, GEO.md §8), used as Jourfold uses it,
  when the person turns it on; it comes with the track editor in 0.2. The switch says what is sent (tile
  requests that reveal the area being looked at) and to which server. Without it the editor uses the offline
  styles, and recordings and photos are the reference.
- Maps in outputs use the offline styles or **OpenFreeMap** vector tiles (the `street` style, from 0.3), drawn
  by Jourfin; editor tiles never appear in an output. Tiles are cached locally, never in the project. An output
  bakes the rendered map with the provider's attribution.
- Elevation from an elevation model (DEM) for drawn parts and legs, and real terrain under the tilted view, are
  later (ROADMAP 1.x, `relief`); both will be opt-in and say what is sent.

## 8. Commands

Recipes change only through commands with entity ids and times, never indexes:

- `ImportRecordings` (with the join suggestion), `RemoveRecording` (only when no track uses it);
- `CreateTrack`, `RenameTrack`, `SetTrackKind`, `RemoveTrack`;
- `AddPart`, `RemovePart`, `MovePart` (before id), `SetPartRange` (keep), `CutRange`, `RestoreRange`;
- `MovePoint`, `RemovePoint`, `SetWaypoints`, `SetLeg`, `ReversePart`;
- `SetJoin`, `SortPartsByTime`, `SplitTrack` (at a time or distance), `JoinTracks`;
- `SetFilter`, `DecidePause`, `SetElevationOffset`.

Each command is validated like every other command (DocumentCommand). The MCP server exposes them with the same
validation, so an assistant can, for example, "cut the lunch break out of the Kegon Falls track".

## 9. Privacy

- A recording often starts and ends at home or at a hotel. The editor offers **"Trim around a place"**: the
  person marks a place, and the track drops what lies within a radius around it at its start and end.
- Exports keep the privacy settings (GEO.md §12): rounding, hidden places, stripped photo metadata. GPX export of
  a track (later) uses the built track, never the raw recordings.
- Imports read files locally. Google location history is cut to the chosen range before anything is stored (§2.3).

## 10. Tests

- Join: sixty one-minute GPX files of a walk in Nara become one track in time order with no visible seams; one
  file missing in the middle gives a dotted connector.
- Cut and trim: the Kegon Falls track without lunch and bus, by commands and undo; distance and moving time
  are correct.
- Retrace: a drawn part snapped to two photos joins the late-starting Fushimi Inari recording; photos on the way
  get manual-provenance positions, never measured.
- Legs: a great-circle flight from Tokyo to Vancouver across the date line (no wrap-around line across the
  map); the ferry from Picton to Wellington; a flight from Frankfurt to Tokyo during the change to summer time in
  Germany.
- Formats: one fixture per format with the same synthetic walk, all building the same track within tolerance; a
  Google history fixture of two synthetic months from which only one day is stored, and the file is not in
  the project.
- From the trip: a trip fixture with a GPX on the Kegon Falls item and three one-minute files on the Nara walk
  gives two tracks with the items' names, kinds and days; an edit survives an update; a deleted track stays
  deleted; a changed attachment asks before switching.
- Duplicates: the same GPX by hand and attached to the trip is one recording with two origins; the walk as GPX and
  as FIT is suggested as a duplicate with the FIT kept (it has accuracy); a phone that ran on after the watch is
  no duplicate; Google history under a watch recording stays a reference.
- Untimed and elevation-less tracks: profile by distance, a diagnostic for `x: time`, no invented heights.
- Views: reference renders of a route, a profile by distance and by time with trimmed pauses, a tilted view, and
  animation frames at 0, 0.5 and 1 of the page time.
- Property tests: building is deterministic; a cut followed by its undo gives the same built track; smoothing
  and simplifying keep endpoints and snapped waypoints; provenance never becomes more certain than its input;
  the order of commands that touch different parts does not matter.
- Fixtures `tracks` (recordings, a joined track, cuts, a drawn part, a leg, pauses) and the trip fixtures
  `tokyo`, `hamburg` and `new-zealand` with synthetic tracks.

## 11. Milestones

| Version | Tracks |
| --- | --- |
| 0.2 Collect | All import formats, recordings from the trip's attachments with a track per item, duplicate detection, tracks with all part kinds, joins and filters, the editor with profile, photo selectors and statistics, the OpenStreetMap editing background opt-in, fusion from tracks. |
| 0.3 First book | `map` element with tracks and per-track styles, the tilted view with a fixed camera, the `elevation_profile` element, track statistics bindings. |
| 0.4 Slideshow | Route animation with head symbols and the profile cursor in slideshows and the presentation mode; tilted keyframes. |
| 0.5 Video | The same in video frames: orbit, fly-along and reveal; photos popping up along the route. |
| 1.x | Elevation from an elevation model, terrain under the tilted view (`relief`), GPX export of a track. |
