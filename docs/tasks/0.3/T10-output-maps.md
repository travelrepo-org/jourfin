# T10 Maps for outputs

Branch: `0.3/t10-output-maps`. Depends on: T02. Read: `docs/GEO.md` §8, `docs/TRACKS.md` §5.3 and §7,
OPEN_QUESTIONS #44 and #48, AGENTS.md ("Privacy").

## Goal

A printed map can show streets and paths when the person wants it, drawn sharply by Jourfin from vector
tiles with the attribution baked in; and a hike can be shown as a tilted map with the track lifted by its
elevation.

## Scope

1. **`street` style** from OpenFreeMap's vector tiles behind `IMapTileProvider`: a MapLibre style subset
   (fill, line, symbol for place names) drawn by `Jourfin.Rendering`, vector in the PDF, attribution in the
   map; opt-in with the same question as the editor map, naming the server and what is sent; tiles cached
   locally, never in the project; offline outputs say which maps would need tiles.
2. **Tilted view** (`view: tilted` on a map element, TRACKS.md §5.3): the map as a plane with a fixed camera,
   the track lifted by its elevation with a curtain, offline styles and `street`; in the inspector the tilt,
   heading and height exaggeration.
3. **Diagnostics**: a `street` map without its tiles cached and the switch off, an attribution covered by
   another element.
4. **Reference renders** of both, with a stored set of test tiles so no test goes online.

## Out of scope

Moving cameras on tilted maps (0.4 and 0.5), terrain from an elevation model (1.x).

## Acceptance

- Without the opt-in no tile is requested for a book (a test with a failing HTTP handler); with it, only tiles
  of the map regions on its pages.
- The Kegon Falls hike renders as a tilted map whose curtain follows the elevation, in the PDF as vector.
