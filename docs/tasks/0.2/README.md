# Milestone 0.2: Collect

Outcome: a project gathers what a trip left behind. Photos and videos come from folders and drag and drop,
recordings from GPX, FIT, TCX, KML, GeoJSON, Google location history and the trip's own attachments. A linked
Jourfold trip gives days, places and journeys and follows each new version within seconds. Tracks are made in
the track editor from recordings, photos, drawn lines and legs. One timeline puts every photo in place with
its provenance, and the Timeline and Map pages show it on offline maps, with OpenStreetMap behind the editors
for those who turn it on. Nothing is laid out yet; that is 0.3.

Order and dependencies:

```text
T01 map data and map view ──────┬──────────────────────────────────────┬──> T08 track editor
T02 media library ──> T03 video, motion photos, 360°                   │        ▲
T04 trips (link, snapshot, follow) ──┐                                 │        │
T05 recordings (formats, import, ◄───┘ attachments, duplicates) ──> T06 track model ──┘
T07 online map styles (after T01) ─────────────────────────────────────────> T08
T09 timeline and map pages (after T01, T02, T04, T06)
T10 fixtures, conformance and compatibility for format 1.1 (alongside; closes the milestone)
```

T01, T02 and T04 can start in parallel. T05 needs T04 only for trip attachments; its readers can start at
once. T06 needs T05's recordings. T08 needs T01, T06 and T07.

| Task | Branch | Summary |
| --- | --- | --- |
| [T01](T01-map-data-view.md) | `0.2/t01-map-data-view` | Natural Earth build, projections, offline `outline` and `minimal` styles, a map view control with pan, zoom and keyboard |
| [T02](T02-media-library.md) | `0.2/t02-media-library` | Folder source, Added files, metadata, hashing and dedup, thumbnails, SQLite cache, import with progress, the Photos page |
| [T03](T03-video-motion-360.md) | `0.2/t03-video-motion-360` | ffmpeg discovery and pinned fallback, `IVideoDecoder`, poster frames, motion photos and Live Photos, 360° detection, raw-file hint |
| [T04](T04-trips.md) | `0.2/t04-trips` | Link Jourfold trips, snapshots, chapters per day, `--from-trip`, following versions, the Trips page, trip fixtures |
| [T05](T05-recordings.md) | `0.2/t05-recordings` | Recording readers for six formats, many-file import with the join suggestion, Google history range, trip attachments, duplicates, format 1.1 recordings |
| [T06](T06-track-model.md) | `0.2/t06-track-model` | Track recipes, parts, joins, filters, pauses, the builder, statistics, commands, format 1.1 tracks and the migration |
| [T07](T07-online-maps.md) | `0.2/t07-online-maps` | Opt-in OpenStreetMap background for the editors, used as Jourfold does; `IMapTileProvider`; configurable server |
| [T08](T08-track-editor.md) | `0.2/t08-track-editor` | Tracks page and the track editor: parts, map with photo selectors, profile, cut, draw, legs, keyboard, screenshots |
| [T09](T09-timeline-map.md) | `0.2/t09-timeline-map` | Fusion from tracks, media placement, clock calibration, the Timeline page and the whole-trip Map page |
| [T10](T10-fixtures-compat.md) | `0.2/t10-fixtures-compat` | Format 1.1 fixtures and migration pair, 0.1.0 samples in `samples/compat`, generators for recordings and tracks |

Decisions for this milestone are in `docs/OPEN_QUESTIONS.md` (#1 to #47). Questions still open are listed
there under "Still open" with the assumption a task makes meanwhile.

The release after this milestone is 0.2.0, made with a release pull request as RELEASES.md §2 describes.
