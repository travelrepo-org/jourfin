# T07 Online map background for the editors

Branch: `0.2/t07-online-maps`. Depends on: T01. Read: `docs/GEO.md` §8, `docs/TRACKS.md` §7, `AGENTS.md`
("Privacy"), Jourfold's `docs/providers.md` (map images) and `src/Jourfold.Application/OnlineMaps.cs`,
OPEN_QUESTIONS #42 and #48, the mockup `TrackDraw` (the background menu).

## Goal

People who want a detailed background while editing turn it on: OpenStreetMap streets and paths behind the
track editor, the Timeline and the Map page, requested exactly the way Jourfold requests them. Nothing is
requested before they do, and the switch says what is sent and to whom.

## Scope

1. **`IMapTileProvider`** in `Jourfin.Geo`: kind (raster or vector), URL template, attribution, terms link,
   whether printed use is allowed, whether it may be used for editors and for outputs. Providers come from
   `templates/maps/providers.yaml` and the user templates folder. OpenStreetMap (raster, editors only) is the
   first; OpenFreeMap (vector, outputs) is listed and implemented in 0.3.
2. **Tile client as Jourfold's.** A User-Agent with the Jourfin version and repository address, at most two
   requests at once, requests dropped for tiles that scrolled away, caching as `Cache-Control` allows with
   conditional renewal (`If-None-Match`, `If-Modified-Since`), `stale-if-error` only within its window, no
   download for offline use, a 250 MB cache that drops the oldest tiles first. Share the code's logic with
   Jourfold's `OnlineMaps` (copy and keep in step; it is a small class).
3. **Configurable server.** Settings → Advanced: the tile server for editors, with the default
   `tile.openstreetmap.org`, so Jourfold and Jourfin can move to another server together.
4. **Opt-in.** The first use asks, naming the server and what is sent (tile requests that reveal the area);
   Settings → Privacy lists the editor map with on/off, the cache size and "Clear map cache". Off by default.
5. **`editing` style.** Draws cached tiles under the same overlays as the offline styles, with the attribution
   always visible. It is never offered in a page's map element and never drawn into an output.
6. **Background menu** in map views (mockup `TrackDraw`): the offline styles and the editor map with badges.

## Out of scope

The `street` style for outputs from OpenFreeMap vector tiles (0.3), routing (0.6).

## Acceptance

- Without the opt-in, no request leaves the computer (a test with a failing HTTP handler); with it, only tile
  requests to the configured server, with the User-Agent and at most two at once.
- Cached tiles are renewed conditionally and shown offline only within `stale-if-error`; the cache stays under
  its cap and can be cleared.
- A page's map element cannot select the `editing` style; a rendered output never contains its tiles.
