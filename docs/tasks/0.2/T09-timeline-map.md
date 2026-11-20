# T09 Timeline and map

Branch: `0.2/t09-timeline-map`. Depends on: T01, T02, T04, T06. Read: `docs/GEO.md` §§2–7, 13,
`docs/JOURFIN_UX.md` (Timeline, Map), the mockups `Timeline` and `Free`, OPEN_QUESTIONS #27.

## Goal

Every photo with a time gets a place with its provenance, cameras with a wrong clock are found and corrected,
and the Timeline and Map pages show the trip as it happened, while a project without times stays calm.

## Scope

1. **Fusion.** `ITripPathBuilder` from built tracks and trip snapshots (GEO.md §5): measured, interpolated,
   inferred, manual; transport legs and stays; tracks' cuts and trimmed pauses as gaps.
2. **Placement.** `IMediaPlacer` (GEO.md §6) with plausibility checks of photo GPS against the path.
3. **Clock calibration.** `IClockCalibrator` per camera (GEO.md §3): from GPS overlap, from flights, assumed
   zone, manual anchor; drift with two anchors; residuals in the inspector.
4. **Timeline page.** Days with the Plan, Tracks and Photos lanes, the day map with provenance styling and
   photo markers, cameras and clocks, photos without a position (mockup `Timeline`); the empty state for
   projects without times (mockup `Free`).
5. **Map page.** The whole trip on one map with tracks, legs and photo markers; drag a photo onto the map to
   place it by hand; style switch.
6. **Commands.** `AnchorPhoto`, `SetCameraOffset`, `PlaceMedia`, `ClearPlacement`, all undoable, overrides kept
   through rebuilds and trip updates.

## Out of scope

Chapters from clustering without a trip and the gazetteer titles (0.4), map elements on pages (0.3).

## Acceptance

- GEO.md's tests: a camera on Europe/Berlin in Japan is found and corrected; a photo without GPS during a
  flight lands on the arc as inferred; a photo without GPS and without a track lands at the scheduled place.
- A photo taken during a trimmed pause is placed at the pause's place, not along a cut range.
- The `no-times` fixture shows the calm empty state and nothing asks for a time.

## Assumptions while questions wait

The default threshold for interpolating across a gap is 2 hours and 50 km, as GEO.md says.
