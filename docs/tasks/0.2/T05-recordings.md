# T05 Recordings

Branch: `0.2/t05-recordings`. Depends on: T04 for trip attachments; the readers can start at once. Read:
`docs/TRACKS.md` §§1–2, `docs/PROJECT_FORMAT.md` §3.3, `docs/MEDIA_SOURCES.md` §4, OPEN_QUESTIONS #40,
#43, #46, #47, the mockups `Tracks` and `TrackImport`.

## Goal

Every recording a traveller has comes into the project unchanged: from files in six formats, many at once,
from Google location history (only a chosen range) and from the trip's attachments, without duplicates.

## Scope

1. **Readers.** `IRecordingReader` in `Jourfin.Geo` for GPX 1.0/1.1, FIT (own decoder of the record
   layout), TCX, KML/KMZ, GeoJSON, the Dawarich export (its ZIP with GeoJSON points or GPX), OwnTracks JSON (also Recorder `.rec` lines) and Google location history (older Takeout and the phone's export). The long ones use the range dialog of §2.3. Points
   with time, position, elevation, accuracy where present; segments; waypoints as markers; device names.
2. **Format 1.1 recordings.** `document/recordings/<id>.yaml` with `origins`, `reference_only`, the
   original as an asset; schema, codec, round trip; the feature flag `tracks` comes with T06.
3. **Import.** Drop or pick any number of files; the join suggestion for consecutive files of one device
   (TRACKS.md §2.2), whose answer T06 turns into a track; progress in the bell.
4. **Google location history.** The range dialog (mockup `TrackImport`): range from trip dates, a chapter or
   selected photos; preview of the range only; suggested parts by activity; only the range is stored, as GPX;
   the source file is never copied, not even into the cache.
5. **Trip attachments.** Track files on schedule items become recordings with `from_trip` origins on link
   and every update (TRACKS.md §2.4); files on the trip or a day become recordings without a track.
6. **Duplicates.** Same bytes → one recording with several origins; same way → the suggestion of §2.5 with
   the more precise one kept and the other `reference_only`; Google history gives way to real recordings.
7. **Commands.** `ImportRecordings`, `RemoveRecording` (refused while a track uses it), `ResolveDuplicate`.

## Out of scope

Tracks from recordings (T06), the editor (T08), FIT developer fields, heart rate and power beyond keeping them
in the original.

## Acceptance

- One synthetic walk in Nara written in all six formats reads to the same points within tolerance.
- Sixty one-minute GPX files produce one join suggestion in time order.
- A Google history fixture of two synthetic months stores one day; the project contains no copy of the file.
- The same GPX imported by hand and attached to the trip is one recording with two origins; GPX and FIT of
  the same walk are suggested as duplicates with the FIT kept.

## Assumptions while questions wait

FIT is decoded by Jourfin's own reader for `file_id`, `record`, `session` and `lap` messages (little and big
endian, compressed timestamps); other messages are skipped and stay in the original.
