# ADR-006: PDF through SKDocument, finished by Jourfin

Status: accepted (0.3, task T04).

## Context

The photo book is a PDF a print service accepts (docs/OUTPUTS.md §2): pages with bleed and trim boxes, fonts
embedded as subsets, text and maps as vectors, photos at a capped resolution, the same pages the canvas shows.
`Jourfin.Rendering` draws with SkiaSharp, and SkiaSharp's `SKDocument` writes PDF from the same drawing calls.
It writes the media box, subset TrueType fonts, JPEG or Flate images, the title and the dates, and a
`%PDF-1.4` header. It does not write trim or bleed boxes, the document language, or a structure tree with
alt text through SkiaSharp's API.

## Decision

- Pages are drawn by `PageRenderer` onto `SKDocument`'s canvas, so there is no second layout engine.
- `PdfWriter` then finishes the file: it adds `/TrimBox` and `/BleedBox` to each page found through the page
  tree, `/Lang` to the catalog, writes the header as `%PDF-1.7`, and rebuilds the cross-reference table.
  Skia writes plain objects without object streams, so this needs no PDF library.
- Photos go in as their visible part only, resampled to the output's resolution (300 dpi print, 150 screen)
  or less, and re-encoded. No original JPEG with its EXIF block is embedded, so no location leaves with a
  picture; "Remove location metadata" is therefore always on for PDFs.
- Creation and modification time come from `OutputOptions.Timestamp`; the same inputs give the same bytes.
- Without a structure tree, alt text and a tagged reading order are missing. The pages are drawn in slot
  order, so text extraction reads them in that order.

## Alternatives

- **A managed PDF library** (PdfSharp, QuestPDF): a second drawing path and a second text engine, against
  ADR-002.
- **Post-processing with qpdf**: another native tool per system for what a few hundred lines do.

## Consequences

- Tagged PDF (structure tree, alt text from `alt`) waits until SkiaSharp exposes Skia's
  `SkPDF::StructureElementNode`, or until Jourfin writes the structure tree in `PdfWriter`.
- There is no PDF rasterizer in the stack, so the reference render of an exported book compares the pages
  `PageRenderer` draws for the export (`Jourfin.RenderTests`), and the PDF itself is checked structurally:
  cross-references, boxes, fonts, images without metadata (`PhotoBookTests`).
- CMYK and PDF/X stay a roadmap item (docs/OUTPUTS.md §2).
