# Milestone 0.3: Arrange and the first book

Outcome: a trip from Jourfold and photos from a folder or from Immich become a PDF photo book, laid out from
templates, finished by hand on a canvas or by an AI assistant through MCP. Pages hold photos (cropped,
rotated, video stills, 360° views), text with bundled fonts, maps with the tracks of 0.2, elevation
profiles and shapes. The calendar uses the same path. Slideshows, the timing of pages and video follow in
0.4 and 0.5.

The order serves the first real book (OPEN_QUESTIONS #49): a trip whose photos are on an Immich server, a
fellow traveller's photos as files and his Dawarich export, sporadic GPX tracks and stitched 360° photos.
After T09 such a book can be made by hand or by an assistant; T10 to T12 complete the milestone.

```text
T01 templates ──> T02 scene renderer ──> T03 stills and 360°
      │                   │──> T04 photo book PDF ──> T11 calendar
      │                   └──> T10 maps for outputs
      └──> T05 storyboard and first draft
T02 + T03 + T05 ──> T06 page editor
T07 library and import browser ──> T08 Immich source
T02 + T05 ──> T09 MCP server (first version)
everything ──> T12 Jourfold launcher, fixtures, screenshots (closes the milestone)
```

T01 and T07 can start at once. T02 needs T01's resolved layouts only for its template tests; its element
renderers can start with T01. T09 can start its reading tools early and adds `render_preview` once T02
renders a page.

| Task | Branch | Summary |
| --- | --- | --- |
| [T01](T01-templates.md) | `0.3/t01-templates` | Template packages, loader and precedence, the layout language and its resolver, bindings, the built-in page templates, theme and presets |
| [T02](T02-scene-renderer.md) | `0.3/t02-scene-renderer` | One scene renderer for canvas and outputs: photos with crop and transforms, text with bundled fonts, shapes, maps with tracks, the elevation profile; reference renders on three systems |
| [T03](T03-stills-360.md) | `0.3/t03-stills-360` | Video and motion photo stills with a frame picker; 360° flat view, panorama strip and little planet in one shader; checked with a DJI Osmo 360 export |
| [T04](T04-photobook-pdf.md) | `0.3/t04-photobook-pdf` | `IOutputFormat` and its registry, the shared PDF writer, the photo book with bleed, spreads and cover, diagnostics, the export dialog and `jourfin export` |
| [T05](T05-storyboard-draft.md) | `0.3/t05-storyboard-draft` | Suggestion scoring, the Storyboard page (chapters, drag between them, merge and split), "Build a first draft" from templates, free order |
| [T06](T06-page-editor.md) | `0.3/t06-page-editor` | The Pages canvas: filmstrip, template gallery, select, move, resize, rotate, crop, text with bindings, map and 360° controls, all by keyboard too |
| [T07](T07-library-import.md) | `0.3/t07-library-import` | The source catalogue in the cache, the import browser with filters (date, place and radius, camera, source, suggested for the trip), reference-counted removal |
| [T08](T08-immich.md) | `0.3/t08-immich` | Immich source with a read-only key, albums, time and place, server thumbnails, originals on import, Live Photos (moved here from 0.6) |
| [T09](T09-mcp.md) | `0.3/t09-mcp` | MCP server, attached and headless, reading and editing tools, `render_preview`, the agent guide, "Connect an AI assistant" (moved here from 0.4) |
| [T10](T10-output-maps.md) | `0.3/t10-output-maps` | The `street` style from OpenFreeMap vector tiles for outputs (opt-in), and the tilted map view with a fixed camera |
| [T11](T11-calendar.md) | `0.3/t11-calendar` | The calendar kind: `calendar_grid`, month and week layouts, presets, the month strip, rendered by the PDF path |
| [T12](T12-launcher-fixtures.md) | `0.3/t12-launcher-fixtures` | "Open in Jourfin" from Jourfold, the `every-template` fixture, reference renders per output, screenshots and README; closes the milestone |

Several tasks may share a pull request, as in 0.2. Decisions are in `docs/OPEN_QUESTIONS.md`; questions still
open are listed there under "Still open" with the assumption a task makes meanwhile.

The release after this milestone is 0.3.0, made with a release pull request as RELEASES.md §2 describes.
