# T06 Track model

Branch: `0.2/t06-track-model`. Depends on: T05. Read: `docs/TRACKS.md` §§3, 6, 8, 10,
`docs/PROJECT_FORMAT.md` §§3.3, 7, 9, `docs/GEO.md` §§4–5, OPEN_QUESTIONS #40, #45.

## Goal

A track is a recipe that builds the same route every time: recording ranges with cuts and moved points, drawn
parts, photo paths and legs, joined and filtered, with pauses decided one by one and statistics. Every change
is a command.

## Scope

1. **Model.** `Track`, `TrackPart` (recording, drawn, photos, leg), joins, filters (spikes, smooth, simplify,
   pauses, elevation), kinds, `from_trip` and `by`, in Core as immutable records with ids; addressing by time
   or distance, never by index.
2. **Builder.** `ITrackBuilder` in `Jourfin.Geo`: deterministic, cached by a hash of recipe and inputs;
   `BuiltTrack` with sections, provenance per point, pauses, statistics (distance, moving and total time,
   ascent, descent, extremes, speed) per part and in total; great-circle and arc legs across the date line.
3. **Suggestions.** Tracks from the import's join answer, one per trip item with attachments, one per
   recording otherwise; pauses detected as suggestions; overrides survive rebuilds and "Updated from trip".
4. **Commands.** All of TRACKS.md §8 with validation, inverse and labels in en and de.
5. **Format 1.1.** `document/tracks/<id>.yaml`, schema, codec, the feature `tracks`, the 1.0 → 1.1 migration
   (a 1.0 track document becomes a recording and a track with one part), the format changelog.
6. **Statistics bindings** for later templates (`track.distance`, `track.ascent`, `track.moving_time`).

## Out of scope

The editor (T08), fusion and placement (T09), rendering in outputs (0.3).

## Acceptance

- Property tests: building is deterministic; a cut and its undo give the same built track; smoothing and
  simplifying keep endpoints and snapped waypoints; provenance never becomes more certain.
- The Kegon Falls case: the lunch pause trimmed and the bus ride cut, by commands; distance and moving time
  as expected. The Fushimi Inari case: a drawn part snapped to two photos joins the late recording.
- Jourfin 0.1.0 opens a file with tracks read-only and says why (the `tracks` feature).

## Assumptions while questions wait

Smoothing is a distance-weighted Gaussian with a sigma of 5, 10 or 20 m for light, medium and strong.
