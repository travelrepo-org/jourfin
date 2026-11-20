# T01 Map data and the map view

Branch: `0.2/t01-map-data-view`. Depends on: 0.1. Read: `docs/GEO.md` §§8–9, `docs/ARCHITECTURE.md`
(Jourfin.Geo, Jourfin.Rendering), `docs/TRACKS.md` §4 (the editor's map), the mockups `Timeline`,
`TrackEditor` and `TrackDraw`.

## Goal

Jourfin can draw a map offline: land, water, borders and places from bundled Natural Earth data, in the
`outline` and `minimal` styles, in a view the person can pan and zoom with mouse and keyboard. Every later map,
in the editor, on the Timeline and in the book, uses this one renderer.

## Scope

1. **Map data.** `mapdata/build.py` downloads a pinned Natural Earth release (version and SHA-256 in the
   script), simplifies admin-0 countries, admin-1 regions, coastlines, lakes and rivers at 1:50m and 1:10m,
   and populated places for the later gazetteer, into a compact binary (FlatGeobuf or a varint format; decide
   and write an ADR). The output is committed or downloaded at build time (decide by size; under 30 MB is
   the target). `THIRD_PARTY_NOTICES.md` names Natural Earth (public domain).
2. **Projections.** Web Mercator for regional maps and an equal-area projection for world views, with bounds
   fitting and padding; great-circle arcs that cross the date line without a line across the map.
3. **Styles.** `templates/maps/outline.yaml` and `minimal.yaml` as declarative style files (TEMPLATES.md §7),
   read by `IMapStyle`; colours from theme tokens, light and dark.
4. **Rendering.** `Jourfin.Rendering` draws a map scene (region, style, layers, lines with provenance
   patterns, markers, labels with simple collision avoidance, scale, attribution) with SkiaSharp. The same
   call renders into the UI and into a bitmap, so tests compare reference renders.
5. **Map view control.** In `Jourfin.UI`: pan by dragging and arrow keys, zoom by wheel, pinch and +/−,
   fit to content, an accessible name and a text summary of what is shown ("Kyoto, 3 tracks, 58 photos").
   Overlay layers (lines, markers, selections) can be added by other views. Smooth at 60 fps for 10 000
   points on the CI machines' software renderer, or a documented lower bound.
6. **Map page.** The Map page shows the project's region with no content yet (an empty state as now, with the
   map behind it), so the control is used in the app from this task on.

## Out of scope

Tracks and photos on the map (T08, T09), online styles (T07), `terrain-soft` and `night` (0.4), the tilted
view (0.3).

## Acceptance

- Reference renders of Japan, New Zealand across the date line, and Hamburg, in both styles, light and dark,
  on Linux, Windows and macOS within tolerance.
- A flight arc from Tokyo to Vancouver is drawn without a line across the map.
- The map view is fully usable with the keyboard; a headless test pans, zooms and fits.
- Building the map data twice gives the same bytes.

## Assumptions while questions wait

Natural Earth data is built by the script in CI and in `eng/package.py`, cached by its checksum, and not
committed when larger than 10 MB.
