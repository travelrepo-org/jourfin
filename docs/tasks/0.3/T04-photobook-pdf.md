# T04 Photo book PDF and the export

Branch: `0.3/t04-photobook-pdf`. Depends on: T02 (T03 for stills in the PDF). Read: `docs/OUTPUTS.md` §§1, 2,
5, 6, `docs/TEMPLATES.md` §6, `docs/JOURFIN_UX.md` §5 and §9 (export), AGENTS.md ("Privacy").

## Goal

A production becomes a PDF a print service accepts: pages with bleed, spreads, a cover with its spine,
fonts embedded, photos at their resolution, and the problems listed before the long render starts.

## Scope

1. **`IOutputFormat`** in Core and the output registry at the composition roots (Desktop, CLI, MCP);
   `Prepare` (cheap, no side effects) and `RenderAsync` (progress, cancellation leaves no partial file).
2. **Shared PDF writer** in `Jourfin.Rendering` over `SKDocument`: vector text and maps, images at original
   resolution capped by the effective-DPI setting (300 print, 150 screen), subset fonts, document title,
   language, alt text from `alt`; deterministic with `OutputOptions.Timestamp`.
3. **Photo book** (`Jourfin.Outputs.PhotoBook`): bleed and optional crop marks, spreads with the gutter, the
   cover as its own page set with the spine from the page count and the preset, home printing (no bleed,
   duplex order), screen version (smaller, links work).
4. **Diagnostics**: effective DPI below 200 (warning) or 120 (error) per photo and view, text outside the safe
   area, missing fonts, missing originals in linked mode, a 360° view below print resolution.
5. **Privacy**: "Remove location metadata" strips EXIF GPS from embedded images; offered wherever locations
   are rendered.
6. **Export dialog** (JOURFIN_UX §9): diagnostics by severity, size estimate, privacy options, target,
   progress with cancel; after export open the file or show it in the folder. **CLI**: `jourfin export`.
7. **Preset editor** (JOURFIN_UX §5): page size, bleed, safe margin, spine formula, cover wrap, notes; saves a
   preset file into the user templates folder; import and export of preset files.
8. **Reference render** of one exported book per system, compared page by page as images.

## Out of scope

CMYK and PDF/X (1.x), the slideshow PDF target (0.4), calendar specifics (T11).

## Acceptance

- The sample trip's first draft exports to a PDF that validates as PDF 1.7, with bleed boxes, embedded
  subset fonts and the spine width from the preset.
- A photo too small for its frame is an error before the render; cancelling leaves no file.
- With "Remove location metadata" no embedded image carries GPS (checked by reading the PDF's images back).

## Assumptions while questions wait

Where SkiaSharp cannot write PDF structure tags, the reading order and alt text are written as far as it can
and an ADR records what is missing.
