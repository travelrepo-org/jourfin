# Jourfin project format v1 (draft)

A Jourfin project is one file with the extension `.jourfin`. It holds everything needed to open the project
on another computer: the document, the media it uses, the tracks, the fonts and the templates. It is not a
Git repository and has no history of its own; undo is in the running app, versions are the user's copies.

## 1. Container

The file is a ZIP archive (ZIP64 allowed) with this layout:

```text
project.jourfin
├── mimetype                     "application/vnd.jourfin.project" stored first, uncompressed
├── jourfin.yaml                 manifest: format version, app version, title, ids
├── document/
│   ├── project.yaml             trips, sources, clocks, themes, fonts, order of the outputs, privacy
│   ├── media.yaml               media catalogue entries
│   ├── recordings/<id>.yaml     one imported recording per file (segments and points; 1.1)
│   ├── tracks/<id>.yaml         one track per file: parts, joins and filters (1.1; TRACKS.md)
│   ├── trip/<id>.yaml           one snapshot per linked trip: days, places, legs, stays, people, attachments (§3.4; 0.2)
│   ├── storyboard.yaml
│   └── productions/<id>.yaml    one production per file, with its pages and elements
├── assets/sha256/ab/abcdef...   content-addressed binaries (photos, videos, clips, audio, SVG, GPX, fonts), stored
├── templates/<id>/              templates used by the project (copies, so the file opens anywhere)
└── cache/                       optional derived data (timeline, thumbnails); may be absent
```

Rules:

- `mimetype` first and uncompressed, so file managers and other tools can sniff the type.
- Media bytes are stored with the ZIP `STORE` method. They are already compressed; storing them means a
  save copies entries byte for byte and does not re-encode. YAML uses `DEFLATE`. Entry times are fixed
  (1980-01-01), so the same project gives the same archive.
- Order: `mimetype`, `jourfin.yaml`, the known documents, then documents and entries this version does not
  know (in their original order), then the assets sorted by hash.
- Saving writes a new file next to the old one and renames it over the old one when complete. Unchanged
  asset entries are copied from the previous archive. A failed save leaves the previous file intact.
- A document whose part of the project did not change is written back with its exact bytes, also when
  another tool wrote it; only changed documents and the manifest's `modified` differ after a save.
- An asset is kept when the model needs it (an item stored in the file, its motion clip, a recording's original, a
  font) or when any document mentions its hash, so assets of data from a newer version stay. Others are
  dropped. A needed asset that is neither in the file nor provided stops the save with `asset.missing`;
  bytes that do not match their hash stop it with `asset.hash-mismatch`.
- Documents and entries this version does not know (`templates/`, a tool's notes) are
  carried over unchanged. `cache/` is not: it is derived and may be stale.
- Paths are forward-slash, UTF-8, no `..`, no absolute paths. A reader rejects anything else.
- Binary identity is the sha256 of the content; the same photo placed twice is stored once.

### Size

A project holds one **library**: the media the user imported. Browsing a source does not put anything
into the project; the source catalogue (everything a folder or server has) lives in the local cache.
Importing copies an item's metadata, a thumbnail and, in a portable project, its original into the
library. Files dropped onto the library or a page, pasted or picked directly belong to the implicit
source `added`, which remembers the original path; in a linked project such a file is embedded anyway
unless the user chooses to keep it linked, because a loose file is likely to move. Any production references library items by id. An item may be in the library without being on
any page, and removing it from a page does not remove it from the library; removing it from the library
is refused while a production references it.

Photo books easily reach several gigabytes. A project is either **portable** (used originals stored in the file; large, exports anywhere) or
**linked** (even used originals stay at the source, only proxies are stored; small, but exports at full
quality need the sources). The mode is chosen when the project is created, in a dialog that explains
both with an estimate of the size; there is no silent default. It can be changed later ("Make portable",
"Make linked"). The UI always says which mode a project is in and what is missing. Re-linking a moved
folder or a different Immich server matches by hash.

## 2. Manifest `jourfin.yaml`

```yaml
format: jourfin/1.1
created_with: Jourfin 0.1.0
id: 0195f36c-4d2c-7701-9c76-b1a215244100
title: Spring in Japan
created: 2026-11-15T09:00:00Z
modified: 2026-11-20T18:21:03Z
mode: portable            # or linked
features: []              # capabilities a reader must know to open the file fully, see §7
extensions: {}
```

## 3. Document files

All document files are YAML with the same conventions as TravelRepo: UTF-8, two-space indent, keys in a
stable order per schema, no flow mappings for entities, no anchors, aliases or explicit tags, no duplicate
keys, times in ISO-8601, durations as ISO-8601 durations (`PT9H`, `PT0.8S`). Every entity has `id`
(UUID v7) and `type`; `extensions` holds namespaced data and is left out when empty. Writers emit keys in
schema order and omit fields with default values, so a tiny edit gives a tiny diff when people keep
projects in a sync folder. Text that a YAML reader could take for something else (`yes`, `1234567`,
`Kyoto: day 3`) is double-quoted.

**Suggested values.** A field Jourfin derives and a person can override (a chapter's title, span, chosen
media and map region; an item's projection) is written as three keys: the value in effect (`title`), the
latest suggestion (`title_suggestion: {value, basis, confidence, reason}`) and, when someone overrode it,
who (`title_by: user` or `assistant`). Without `_by` the value follows the suggestion; a new suggestion
never replaces an overridden value.

### 3.1 `project.yaml`

```yaml
id: ...
type: project
title: Spring in Japan
language: en            # language of texts the user writes; not translated
trips:                                                     # any number; a book usually has one, a calendar several
  - id: ...
    type: trip
    path: /home/alex/Documents/Jourfold/Spring in Japan    # as last seen; may be stale
    remote: https://github.com/alex-travels/spring-in-japan.git     # optional
    commit: 3f9c1e...                                       # snapshot taken at this commit
    variant: main                                           # Git branch; shown as variant to users
    imported: 2026-11-15T09:02:11Z
    snapshot: trip/<id>.yaml
sources:
  - id: ...
    type: source
    kind: added                 # the implicit "Added files" source: drag and drop, clipboard, file picker
    name: Added files
  - id: ...
    type: source
    kind: folder
    name: Camera 2027
    root: /home/alex/Pictures/Japan 2027
    include: ["**/*.jpg", "**/*.heic", "**/*.mp4"]
  - id: ...
    type: source
    kind: immich
    name: Home Immich
    server: https://photos.example.org
    album: 7b2c...           # or a time range
    # the API key is in the OS secret store, never here
clocks:
  - id: ...
    type: clock
    camera: "SONY ILCE-7M4 / 0123456"      # make, model, serial if present
    offset: PT9H                           # add to the camera's wall time to get the true local time
    zone: Asia/Tokyo                       # zone the corrected wall time belongs to, if known
    basis: calibrated                      # calibrated | manual | assumed
    anchor:                                # how it was calibrated, for the inspector
      media: ...
      track_point_time: 2027-04-03T02:14:00Z
    residual: PT8S                         # calibrated: the typical time error of the photos it used
    reference: 2027-04-03T11:14:22         # the wall time where the offset holds; the camera ran on one UTC offset
    drift: PT-20S                          # per day, from two anchors; absent when the clock keeps time
    anchors:                               # manual: photos someone dated; the offset and drift follow from them
      - {media: ..., at: 2027-04-02T00:55:00Z}
      - {media: ..., item: <schedule item id>}   # "taken during this visit"
themes: [...]
privacy:
  hide_places: [<place id>]                # never rendered on maps or written into exports
  round_coordinates_to_m: 0                # 0 = exact
fonts:                                     # font files that travel with the project (§4)
  - {id: ..., type: font, family: Caveat, style: Regular, license: OFL-1.1, origin: user, file: {algorithm: sha256, value: ...}}
outputs: [<production id>, ...]            # the order of the productions, which live one per file
extensions: {}
```

### 3.2 `media.yaml`

```yaml
type: library
items:
  - id: ...
    type: media
    kind: photo                     # photo | video | audio | graphic
    hash: {algorithm: sha256, value: ab12...}
    stored: original                # original | proxy | none (metadata only)
    name: DSC01234.JPG
    media_type: image/jpeg
    source: <source id>
    source_ref: "2027/04/DSC01234.JPG"      # path or Immich asset id, for re-linking
    width: 7008
    height: 4672
    duration: null                  # videos: ISO duration
    frame_rate: null                # videos: frames per second
    audio: false                    # videos: whether there is sound
    projection: flat                # flat | equirectangular (360°); see VIDEO_AND_360.md
    projection_suggestion: {value: flat, basis: metadata, confidence: 1, reason: ...}   # see "Suggested values"
    projection_by: null             # user or assistant when overridden
    initial_view: null              # 360°: {yaw, pitch, roll} from the file's metadata
    motion: null                    # motion photo or Live Photo: the clip that belongs to the photo
    #  {hash: {algorithm: sha256, value: ...}, media_type: video/mp4, duration: PT2.9S, still: PT1.5S}
    camera: "SONY ILCE-7M4 / 0123456"
    taken:
      wall: 2027-04-03T11:14:22     # as recorded by the device
      clock: <clock id>             # applied offset
      instant: 2027-04-03T02:14:22Z # derived: corrected
      confidence: exact             # exact | minute | hour | day | unknown
      basis: local_calibrated       # utc | zoned | local_calibrated | local_uncalibrated | day | unknown
      offset: "+09:00"              # the UTC offset the file recorded with the time, if it did
    position:
      latitude: 35.0116
      longitude: 135.7681
      altitude: 54
      provenance: interpolated      # measured | interpolated | inferred | manual
      from: <track id>              # or place id for inferred
      accuracy_m: 25
    gps:                            # the device's own fix while the position is something else (placed by
      latitude: 34.9858             #   hand, or the track's place because the fix did not fit); absent while the
      longitude: 135.7588           #   position is the fix itself, so most files never have it
      accuracy_m: 10
    rating: 0
    tags: [temple]
    caption: Fushimi Inari in the morning
    alt: Red torii gates lined up along a path
    people: [<trip person id>]
    extensions: {}
```

`projection` is derived (from metadata, or suggested from a 2 : 1 aspect ratio) and the user can change
it; `projection_by` marks the override, which a re-import keeps. A motion photo is one item: its clip is a separate asset referenced by `motion.hash`, and `still`
is where in the clip the photo was taken.

`position.provenance` is required whenever `position` is present. A reader that finds a position without
provenance treats it as `manual` and reports a warning.

`taken.instant`, `taken.clock` and a `position` other than `manual` are derived by fusion (GEO.md §§3–6) and
rewritten after every change that touches their inputs; `manual` positions and clocks with `basis: manual`
are the person's and are never rewritten. A reader that does not know `gps`, `taken.offset` or the new clock
fields keeps them as unknown fields; nothing else depends on them (format 1.1).

### 3.3 Recordings and tracks

A **recording** is an imported file's points, unchanged (TRACKS.md §2). It lives in
`document/recordings/<id>.yaml` (schema `recording.schema.json`):

```yaml
id: ...
type: recording
name: Kegon Falls walk
device: Garmin 4315
source_name: 2027-04-05-hike.fit
source_format: fit            # gpx | fit | tcx | kml | kmz | geojson | dawarich | owntracks | google-history
range: {from: ..., to: ...}   # long histories only: the imported range; the source file is not stored
origins:                      # where it came from; a second import of the same bytes adds an origin
  - {kind: trip, name: kegon-falls.gpx, trip: <trip link id>, item: <schedule item id>, file: assets/sha256/ab/ab…}
  - {kind: import, name: 2027-04-05-hike.fit}
  - {kind: trip, name: ferry.gpx, trip: ..., file: ..., gone: true}   # no longer in the trip; the recording stays
reference_only: true          # suggested (TRACKS.md §2.5): kept as a reference to a more precise duplicate
reference_only_suggestion: {value: true, basis: content, confidence: 0.8, reason: Suggestion.SameWay}
same_as: <recording id>       # the duplicate it was compared with
join_group: <group id>        # suggested (§2.2): consecutive recordings of one device to join; null when declined
join_group_suggestion: {value: <group id>, basis: content, confidence: 0.7, reason: Suggestion.JoinRecordings}
accuracy_m: 5                 # the median recorded accuracy, when the file records one
original: {algorithm: sha256, value: ...}   # the file as imported; for a long history the range written as GPX
segments:
  - points:
      - ['2027-04-05T04:30:00Z', 36.73801, 139.50192, 1268.4]   # time, lat, lon, ele? as compact lists
      - [null, 36.73811, 139.50171]                              # a point without time
markers:                      # waypoints and placemarks
  - {name: Kegon Falls, latitude: 36.7383, longitude: 139.5014}
activities:                   # what a history says was done: suggested parts (TRACKS.md §2.3)
  - {from: ..., to: ..., kind: walk}
extensions: {}
```

Points use compact flow sequences; this is the one place where flow style is allowed, because recordings
have thousands of points. Suggested values follow the rule at the start of §3: the value, `<key>_suggestion` and `<key>_by`.
A recording's original is always stored in the file, also in a linked project, because the file it came from
may be a history that must not stay referenced or a trip attachment that may change.

A **track** is a recipe of parts, joins and filters (TRACKS.md §3), in `document/tracks/<id>.yaml`:

```yaml
id: ...
type: track
name: To Kegon Falls
kind: hike                    # hike | walk | run | bike | car | bus | train | ferry | flight | other
chapter: <chapter id>         # optional; otherwise by time
source: {kind: trip, trip: <trip link id>, item: <schedule item id>}   # what Jourfin suggested it from:
                              #   trip (an item's track files), join (group: <id>), recording (recording: <id>);
                              #   absent on a track made by hand
edited: true                  # someone changed the suggested track: updates leave it as it is
parts:
  - id: ...
    type: recording
    recording: <recording id>
    keep: {from: ..., to: ...}            # optional: trim start and end
    cut: [{from: ..., to: ...}]           # optional: ranges taken out
    points: [{time: ..., move_to: [36.71921, 139.49812]}, {time: ..., remove: true}, {at_m: 120.5, remove: true}]
    segments: [0, 2]                      # optional: which segments of the file
    reversed: true                        # optional: the route recorded the other way
  - {id: ..., type: drawn, join: line, waypoints: [{at: [36.7380, 139.5021], time: ..., elevation: 1270, media: <id>}]}
  - {id: ..., type: photos, kind: walk, select: {chapter: <id>, from: ..., to: ..., camera: SONY ILCE-7M4, media: [<id>]}}
  - {id: ..., type: leg, join: gap, kind: flight, from: {place: <trip place id>}, to: {point: [34.43, 135.24]}, shape: great_circle, start: ..., end: ...}
filters:                      # left out while all are the defaults
  spikes: {on: true}
  smooth: {strength: light}   # off | light | medium | strong (Gaussian over 5, 10 or 20 m)
  simplify: {on: false, tolerance_m: 3}
  pauses: {on: true, min: PT3M, radius_m: 25, decisions: [{at: 2027-04-05T03:20:00Z, action: trim}]}
  elevation: {smooth: light, fill_gaps: true, offsets: [{part: <id>, metres: -4.0}]}
extensions: {}
```

`join` (`direct` when left out, `line`, `gap`) says how a part connects to the one before it. A media id on a waypoint
snaps it to that photo, which then gives its position and time. Deleted suggestions are listed in `project.yaml`
as `declined_tracks: [<source key>]`, so updates and imports do not bring them back.

Parts, waypoints, cuts and pause decisions are addressed by time or distance, never by index. The built
track is derived and may be cached under `cache/`; it is never canonical. Map elements name tracks
(`tracks: [id]`), and elevation profile elements likewise (TRACKS.md §5).

### 3.4 Trip snapshots

One per linked trip: a reduced copy of what Jourfin uses, so the project opens without the trip
repository. Media items, chapters, legs and places carry the id of the trip they belong to; bindings
such as `{{trip.title}}` resolve to the chapter's trip, and `{{trips[]}}` lists all of them for a cover.

```yaml
id: ...                       # the trip link's id: one snapshot per link
type: trip_snapshot
trip: ...                     # the trip's own id in TravelRepo
title: Spring in Japan
start: 2027-04-02
end: 2027-04-09
timezone: Asia/Tokyo
people:
  - {id: ..., name: Alex}
places:
  - {id, name, local_name, latitude, longitude, timezone}
days:                         # every day from start to end, also days without plans, in the trip's zone
  - date: 2027-04-05
    items:
      - id: ...
        title: Kegon Falls
        kind: nature          # TravelRepo's classification: transport, accommodation, food, sightseeing, …
        category: nature      # as written in the trip, when it is
        precision: day_part   # left out when exact; also approximate, window, all_day, group (a day trip)
        start: 2027-04-05T04:30:00Z
        end: 2027-04-05T06:00:00Z
        timezone: Asia/Tokyo  # left out when it is the trip's
        place: ...
        people: [...]
        files:                # attachments: a GPX of the walk (TRACKS.md §2.4), a ticket photo
          - {path: assets/sha256/ab/ab…, name: kegon-falls.gpx, media_type: application/gpx+xml, hash: {algorithm: sha256, value: ab…}, length: 512}
        parent: ...           # the item it belongs to, such as the day trip
unscheduled: [...]            # items without a day yet, the same shape
legs:                         # transport with both ends: for arcs and lines
  - {id, kind: flight, from: <place>, to: <place>, start, end}
stays:
  - {id, place, nights: [2027-04-03, 2027-04-04, 2027-04-05]}
```

Times are instants; `timezone` says where they are shown. An item is listed on the day it starts in its own zone,
so the flight from Frankfurt at 13:20 is on the day it leaves. Cancelled items are left out. Attachments are
described, not copied; T05 imports track files from them as recordings.

The snapshot is derived and refreshed from the trip, automatically while Jourfin follows the trip's versions
(`follow: versions`, the default; `changes` follows every save, `off` never) or when the user asks
("Update from trip" or "Use them now" for unsaved changes, recorded as `commit` plus `unsaved: true`); edits to the snapshot are
not allowed. Chapters and captions that were derived from it keep a reference so they can be
refreshed or kept: one chapter per trip day by default, titled from the day's places, all suggestions (GEO.md §7).
A snapshot's unknown fields are kept while it is unchanged; refreshing derives it anew from the trip, so a field
another version added is replaced with what this version derives. A version before 0.2 carries the document
over unchanged.

### 3.5 Storyboard

```yaml
type: storyboard
chapters:
  - id: ...
    type: chapter
    title: Temples of Kyoto
    title_suggestion: {value: Kyoto, basis: trip, confidence: 0.9, reason: Suggestion.ChapterFromTripDays}
    title_by: user                         # the user renamed it; rebuilds keep it
    span:                                  # trip days and/or a time range; absent for a named group
      days: [2027-04-03, 2027-04-04]
    span_suggestion: {value: {days: [2027-04-03, 2027-04-04]}, basis: trip, confidence: 1, reason: ...}
    media: [<media id>, ...]               # chosen; order matters
    candidates: [<media id>, ...]          # suggested, not chosen
    region: {auto: true, padding: 0.1}     # or explicit bounds: {south, west, north, east}
    notes: Rain in the afternoon
    trip: <trip id>                        # when derived from a trip
```

`basis` is one of `metadata`, `trip`, `clustering`, `score`, `content`, `template`.

### 3.6 Productions

A project holds any number of productions of any kind; they share the library, the trip snapshot and the
storyboard, and each has its own pages. Kinds in v1: `photobook`, `slideshow`, `video`, `calendar`.

```yaml
id: ...
type: production
kind: photobook                 # photobook | slideshow | video | calendar; extensible
title: Spring in Japan          # shown in Produce; several productions may share a kind
preset: jourfin.presets.a4-landscape
theme: <theme id>
unit: mm                        # mm for print, px for screen
page_size: {width: 297, height: 210}
bleed_mm: 3                     # print only
pages:
  - id: ...
    type: page
    chapter: <chapter id>
    template: jourfin.pages.two-photos-map
    template_params: {gap: 6}
    duration: PT6S              # slideshow and video only
    transition: {kind: dissolve, duration: PT0.8S}
    edited: true                # the user changed the layout; rebuilds keep this page
    elements:
      - id: ...
        type: photo
        slot: left
        media: <media id>
        frame: {x: 12, y: 12, width: 130, height: 186}
        group: <uuid>                                    # optional, any element: elements of one group on a page move together
        transform: {rotate: 0, mirror_x: false, scale: 1.0, perspective: null}
        crop: {x: 0.1, y: 0, width: 0.8, height: 1}      # fractions of the source
        mask: rounded
        corner_radius: 3
        motion: {from: {...}, to: {...}}                 # video only, keyframed
        caption: "{{media.caption}}"
        alt: "{{media.alt}}"
        still: null                                      # video or motion photo: the frame shown, e.g. PT3.2S
        view: null                                       # 360°: see the video element below
      - id: ...
        type: video                                      # slideshow and video; static outputs show `still`
        slot: right
        media: <media id>
        frame: {...}
        clip: {from: PT12S, to: PT18.5S}                 # in the source
        volume: 0.0                                      # 0 = muted (the default), 1 = as recorded
        speed: 1.0
        still: PT14S
        view:                                            # 360° only
          mode: flat                                     # flat | panorama | planet
          yaw: 120                                       # degrees; pitch, roll likewise
          pitch: -10
          roll: 0
          fov: 75                                        # flat: field of view in degrees
          keyframes:                                     # slideshow and video: a moving view
            - {at: 0.0, yaw: 120, pitch: -10, fov: 75}
            - {at: 1.0, yaw: 200, pitch: 0, fov: 90, easing: ease-in-out}
      - id: ...
        type: map
        slot: map
        frame: {...}
        style: jourfin.maps.outline
        region: {auto: true, padding: 0.1}
        layers: [land, borders, track, legs, media_markers, place_labels, attribution]
        tracks: [<track id>]                             # default: the chapter's tracks
        view:                                            # optional; absent = top (TRACKS.md §5.3)
          mode: tilted                                   # top | tilted
          bearing: 35                                    # degrees the camera looks towards
          pitch: 55                                      # 0 to 75
          fit: track                                     # track | region
          lift: 3.0                                      # elevation exaggeration; 0 = flat
          curtain: true
          # keyframes (slideshow and video, later) are kept by versions that do not read them
        animate: {kind: draw_track, pacing: time, duration: PT4S, head: {symbol: walker}}   # slideshow and video
      - id: ...
        type: elevation_profile
        frame: {...}
        tracks: [<track id>]
        x: distance                                      # distance | time
        pauses: trim                                     # with x: time: keep | trim
        y: {from: auto, to: auto, exaggeration: 1.0}     # metres; a fitted range is at least 200 m ÷ exaggeration
        units: metric                                    # metric | imperial
        fill: "@track-soft"
        line: {stroke: "@track", width_pt: 1.4}
        markers: [highest, photos, pauses]
        labels: [start, end, highest]
      - id: ...
        type: text
        frame: {...}
        text: "Day {{chapter.day_number}} · {{chapter.title}}"
        style: {font: "Plus Jakarta Sans", weight: 600, size_pt: 18, color: "@text"}
        align: {horizontal: start, vertical: center}
      - id: ...
        type: shape
        shape: rect
        frame: {...}
        fill: "@accent-soft"
```

A calendar production adds a `calendar` block and uses `calendar_grid` elements:

```yaml
kind: calendar
preset: jourfin.presets.calendar-a3-portrait
calendar:
  start: 2028-01                # first month
  months: 12
  layout: month                 # month | week; switchable, pages are rebuilt from templates
  week_start: monday
  locale: de                    # month and weekday names
  week_numbers: true            # ISO week numbers in the grid; absent = false. Jourfin 0.2 opens such a file but
                                # forgets this one setting when it saves (it did not keep unknown calendar fields);
                                # from 0.3 unknown fields of the calendar block are kept.
  holidays: null                # optional holiday set id; none in v1
pages:
  - type: page
    template: jourfin.pages.calendar-month
    month: 2028-01
    # week: 2027-12-27            # week pages: the week's first day; month is then the month the week belongs to
    elements:
      - type: photo ...
      - type: calendar_grid
        frame: {...}
        month: "{{page.month}}"
        marks: [{date: 2028-01-14, text: "Mum's birthday"}]
```

Colors starting with `@` reference theme tokens; literal colors are hex. Text may contain bindings
(`{{...}}`), resolved at render time from the trip snapshot, the chapter and the media item; the resolved
text is also stored as `resolved_text` when the user freezes it ("Detach from trip").

## 4. Fonts

`project.yaml`'s `fonts` lists every bundled font file with family, style, the license as the file declares
it, where it came from (`user` or `template`) and its bytes in the asset store. Only fonts the user added as files, and fonts that ship with
templates, are bundled. System fonts are never copied into a project: many may not be redistributed. A
text that uses a system font renders with it on this computer and gets a diagnostic ("uses the system
font Segoe UI; other computers will substitute") with a one-click "Add a font file to the project" to
replace it. A missing font is reported in diagnostics with the substitution used; the output never
silently changes typeface without a warning.

## 5. Templates

Templates used by a production are copied into `templates/<id>/` with their version. A project opened with
a newer built-in template of the same id uses its own copy until the user chooses "Update template", so a
file renders the same wherever it is opened. See TEMPLATES.md.

What counts as used: the page templates of every page, each production's preset, the theme templates and the
map styles of map elements. Jourfin copies a template in when a change starts using it and drops it when nothing
uses it any more, in the same undo step as the change. A package holds text files only (`template.yaml`, SVG
decorations, Markdown); the gallery preview is not copied, since it is made from the manifest. A package another
tool put there, or one Jourfin cannot read, is kept as it is and simply not used; it does not make the file
invalid (`jourfin template validate` says what is wrong with a package). Since 0.3; Jourfin 0.2 keeps
`templates/` as entries it does not know, so nothing is lost.

## 6. Schema and validation

JSON Schema 2020-12 documents in `schemas/jourfin/1.0/` constrain each YAML file. Validation steps:

```text
ZIP structure -> mimetype -> manifest version -> per-file schema -> semantic checks
```

Semantic checks: referenced ids exist, no element is referenced by index or page by number, media hashes present in `stored: original` entries exist in
`assets/`, positions carry provenance (a position without one is read as `manual` with the warning
`position.no-provenance`), chapters reference known media, durations present for time-based kinds
(warning), clips end after they start, no two entities share an id. Template ids are checked once the
template catalogue exists (0.3).

The codes are stable (`ref.missing`, `asset.missing`, `schema.invalid`, …; `Jourfin.Format.FormatCodes`)
and their texts are in the strings, so `jourfin validate`, the problems list and the bell say the same.

Validation and semantic checks are separate, as in TravelRepo.

## 7. Compatibility

- **Unknown fields** anywhere are preserved through read, edit and write: on entities, inside nested
  values (a `frame`, a `taken`, a keyframe in a list) and on documents. The reader keeps what it did not
  read with the entity, in the shape it had; the writer merges it back in place, after the known keys and
  in its original order. An element type this version does not know is kept whole and not drawn. A document that
  is rewritten (edited, or migrated from an older version) keeps every value; a plain scalar the writer cannot
  emit plain where it stands, such as `2027-10-03T19:00:00Z` inside an inline map, comes out quoted, once.
- **Extension namespaces**: `extensions.<vendor>.<key>` for anything not in the schema. Jourfin's own
  experimental data uses `extensions.jourfin.*`.
- **Format version**: `jourfin/1.x` readers open any `1.y` file. Features a reader must understand to show
  the file fully are listed in `features`; a reader that lacks one opens the file read-only and says what
  it cannot show, rather than refusing or dropping data.
- **Migrations**: `Jourfin.Format` migrates older minor versions in memory on open; the file is rewritten
  in the new version only when the user saves. Each migration has a fixture pair (before, after).
- **Templates**: a template id with a version; a project pins the version it embeds.
- **Older Jourfin and newer file**: a newer minor version opens and, when saved, keeps its version, since
  its unknown data is preserved; it opens read-only only when `features` names something this version
  lacks. A newer major version is refused with `format.newer-major`, naming both versions.
- **One writer**: while a project is open for editing, a sidecar `<file>.lock` holds the process id, the
  computer and the time. A second opener gets the file read-only and is told who has it. A lock whose
  process is gone on the same computer and that is older than a day is stale and can be taken over after
  a confirmation (command line: `--force`).

Every change to the format needs: schema update, round-trip test, migration or feature flag, fixture in
`samples/`, and an entry in the format changelog section of this document.

## 8. Fixtures and conformance

Fixtures are source trees under `tests/fixtures/<name>/` laid out like the archive (without `mimetype`), so
they can be reviewed as text; a test helper packs them. An optional `expected.yaml` lists the diagnostic
codes a fixture documents on purpose. Two packed samples are committed in `samples/` and checked against
their sources (`JOURFIN_UPDATE_SAMPLES=1` rewrites them).

| Fixture | What it proves |
| --- | --- |
| `minimal` | One page, one small generated photo, no trip: the smallest complete project. |
| `no-trip` | Photos with times and measured positions, chapters suggested by clustering (one renamed by hand), a map element; no trip anywhere. |
| `no-times` | Photos without any time or position, chapters named and filled by hand; nothing asks for a time and nothing is suggested. |
| `linked` | A linked project whose originals stay in `tests/fixtures/linked-originals/`, one of them missing; a position without provenance, read as manual with the warning it declares. Reporting missing originals comes with re-linking in 0.2. |
| `every-template` | The sample trip linked into a portable project with six small photos: a photo book with a page from each book template, an upright German calendar (Monday weeks, week numbers) and a landscape English one (Sunday weeks) that between them use every calendar template, with week pages and marks; the templates travel embedded. |
| `two-outputs` | One library shared by a photo book and a two-month calendar; one photo is used by both (reference count 2), calendar marks and month pages. |
| `older-version` | An early 1.0 file without the language and the order of the outputs; it goes through the real 1.0 → 1.1 step and the suite's test step to 1.2, which adds the language, so the migration pipeline is proven to run. |
| `unknown-extensions` | Unknown fields at every level (manifest, entities, nested values such as a frame or a 360° keyframe, list items), vendor extensions, an element type this version does not know, an unknown source kind, a document (`document/acme-notes.yaml`), a trip snapshot and an embedded template. Everything survives opening and saving, also when its document is rewritten. |

| `tokyo` | The sample trip "Spring in Japan" linked: its snapshot (eight days, a day trip with its parts, a day part and an all-day item, two flights across zones, three trains, two stays, a GPX and a ticket photo attached), one chapter per day, and the GPX of the walk to Kegon Falls as a recording with its trip origin and its original. |
| `hamburg` | "Autumn in Hamburg" linked: a night walk in the hour that happens twice when summer time ends, a day without plans that still gets a chapter. |
| `tracks` | Tracks as recipes (1.1): three one-minute recordings joined into one track, the Kegon Falls hike with the bus ride cut and the lunch pause trimmed, a walk drawn by hand and a flight leg as an arc; the file lists the feature `tracks`. |
| `new-zealand` | "Summer in New Zealand" linked: the Picton–Wellington ferry and a flight from Auckland across the date line that lands on the same date it left. |
| `recordings` | One recording per format Jourfin reads (GPX, FIT, TCX, KML, KMZ, GeoJSON, a Dawarich export, an OwnTracks `.rec` file, one day of a Google location history), each a short walk at another place and day of the sample trip, with its original in the asset store and its suggested track. |
| `older-version-track` | A 1.0 file with two tracks as 1.0 wrote them (points in `document/tracks/`): one from a watch with its GPX original and a field this version does not know, one in two segments. |
| `older-version-track-migrated` | What the 1.0 → 1.1 step makes of `older-version-track`, saved as 1.1: a recording and a track with one recording part each, the ids derived from the track's. `MigrationPairTests` checks that the step gives exactly these bytes. |
| `embedded-templates` | A photo book whose pages come from built-in templates (a text page someone wrote, a trip summary), with the templates, the preset and the map style it uses copied into `templates/<id>/` (§5). |
| `clocks` | Clocks and places (GEO.md §§3–6): a camera on German summer time in Kyoto calibrated against a walk (offset, zone, residual, reference), a phone with `taken.offset` whose stale fix is kept in `gps` while the walk gives its place, a camera dated by two anchors with its drift, and a photo placed by hand. Fusing it again changes nothing. |

The three trip fixtures are written by `TripProjectFixtures` from the TravelRepo trips the tests build
(`tests/fixtures/trips/README.md`); `JOURFIN_UPDATE_FIXTURES=1` writes them again, otherwise the test checks
they still say what a fresh link says. Photos and tracks join them with T05 and T06. `every-template` for render
tests comes with templates in 0.3.

**The conformance suite** (`tests/Jourfin.Tests/Conformance`, `dotnet test --filter Category=Conformance`)
puts every fixture through the same checks: it validates with exactly the expected diagnostics, opens, saves
and reads back to a structurally equal project, compares the bytes of every untouched document and unknown
entry, validates the written file again, and migrates through a test step to 1.2. Every change to the format
must keep it green. Generated projects (`tests/Jourfin.Tests/Generators/ModelGen.cs`: all element kinds,
suggestions, 360° views, clips, motion photos, recordings with every optional field, tracks with every part
kind, join and filter, clocks calibrated and anchored, times with recorded offsets, fixes kept aside, unknown data
at every level) round-trip 1000 times per run. Deleting a required field of a track (`name`, `parts`) fails the
suite with the field and the track's id.

**Compatibility with released files**: `samples/compat/<version>/` holds the packed samples of every released
version as it committed them (`0.1.0/` from the start). `CompatibilityTests` opens each with the current code for
editing, validates it, saves it and reads it back with every value; each release pull request adds its folder
(RELEASES.md §2).

## 9. Format changelog

- 1.1, since 0.3: embedded templates are read and written (§5), fixture
  `embedded-templates`. The container layout of `templates/` was specified from 1.0; older versions keep the
  entries unchanged, so the format version stays 1.1. Also since 0.3: the map element's `tracks` and the
  `elevation_profile` element (§3.6, TRACKS.md §5.1–5.2); Jourfin 0.2 keeps `tracks` as an unknown field and the
  profile as an unknown element. A track a page shows by its id cannot be removed or joined away
  (`track.in-use`), and a suggested one stays when its recording is re-read. Fixture `tracks` has such a page.
- 1.1 (0.2): `document/recordings/` (imported recordings, `type: recording`, from T05) and track recipes in
  `document/tracks/` (`type: track` with parts, joins and filters, T06); `declined_tracks` in `project.yaml`.
  The 1.0 → 1.1 migration turns a 1.0 `type: track` document (points) into a recording and a track of the same id
  with one recording part; the new ids are derived from the track's, so it is deterministic. Files that have
  tracks list the feature `tracks` in `features`, so Jourfin 0.1 opens them read-only and says why. Also read and
  written since 0.2: `document/trip/<id>.yaml` (`trip.schema.json`, §3.4), which Jourfin 0.1 carried over
  unchanged. Also in 1.1, from T09: a media item's `gps` (its own fix while its position is something else),
  `taken.offset` (the offset the file recorded), and a clock's `residual`, `reference`, `drift` and `anchors`;
  readers that do not know them keep them as unknown fields. Fixtures `tokyo`, `hamburg`, `new-zealand`, `tracks`,
  `recordings`, `clocks` and the migration pair `older-version-track` / `older-version-track-migrated`; the 0.1.0
  samples in `samples/compat/0.1.0/`.

- 1.0 (draft): initial. Fixed in 0.1: fonts in `project.yaml` with bytes in the asset store; `outputs`
  orders the productions; suggested values as value, `_suggestion` and `_by`; an unknown element type is
  kept as it is; a file of a newer minor version keeps its version when saved by this one.
