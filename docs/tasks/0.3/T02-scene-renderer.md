# T02 Scene renderer

Branch: `0.3/t02-scene-renderer`. Depends on: T01 for template tests. Read: `docs/ARCHITECTURE.md` §9,
`docs/PROJECT_FORMAT.md` §3.6, `docs/TRACKS.md` §5.1–5.2, `docs/GEO.md` §8, `docs/OUTPUTS.md` §1.

## Goal

One renderer draws a page the same way on the canvas, in a PDF and later in slides and video frames. It is
deterministic, tested against reference images on Linux, Windows and macOS, and has no second layout engine.

## Scope

1. **Scene graph** in `Jourfin.Rendering`: a page and its elements become a scene of drawables in the
   production's unit; the same scene draws to a raster canvas, the PDF canvas and later frames. Units, bleed
   and safe area are properties of the scene.
2. **Photo**: fit and fill, crop (pan and zoom within the frame), rotation, mirror, masks (rounded, circle),
   EXIF orientation; images from the cache at the size the target needs (proxy for the canvas, original for
   output); a placeholder for a missing original with its name.
3. **Text**: HarfBuzz shaping through SkiaSharp, the bundled fonts only (system fonts as a fallback with a
   diagnostic, never embedded), wrapping, alignment, line height, styles from the theme, bindings resolved,
   overflow reported.
4. **Shapes**: rectangles, rounded rectangles, ellipses and lines with theme colours.
5. **Map element**: the existing map renderer with tracks per track style (colour, width, dash from the
   theme and the part's kind), provenance styling, start, end, photo and pause markers, legs as arcs, region
   auto, fixed or fitted to the chapter, attribution always drawn.
6. **Elevation profile element** (TRACKS.md §5.2): by distance or time, trimmed pauses left out, photos
   and pauses marked, axes from the theme. Track statistics bindings (`track.distance`, `track.moving_time`,
   ascent) for text.
7. **Reference renders**: `Jourfin.RenderTests` renders scenes to PNG and compares with committed references
   within a tolerance on all three systems; `JOURFIN_UPDATE_RENDERS=1` writes them. Hidden text and colour
   regressions are caught.

## Out of scope

Stills and 360° (T03), the PDF writer (T04), the canvas interaction (T06), the tilted view and vector tiles (T10).

## Acceptance

- Each element kind and each built-in template has a reference render that passes on Linux, Windows and macOS.
- Rendering the same page twice gives the same pixels; rendering it for the canvas and for print gives the
  same layout at different resolutions.
- A text that overflows its frame, a missing font and a missing original each give a diagnostic, not a crash.
