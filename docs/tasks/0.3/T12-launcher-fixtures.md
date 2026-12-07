# T12 Jourfold launcher, fixtures and screenshots

Branch: `0.3/t12-launcher-fixtures` (and the same branch name in Jourfold for its part). Depends on: all
others; closes the milestone. Read: `docs/jourfold-integration.md`, `docs/PROJECT_FORMAT.md` §§7–8,
`docs/screenshots.md`, `docs/EXAMPLE_DATA.md`.

## Goal

The first usable release is held in place: Jourfold opens a trip in Jourfin, every template and output is
covered by fixtures and reference renders, and the README shows the book being made.

## Scope

1. **"Open in Jourfin" from Jourfold** (jourfold-integration.md): the launcher file Jourfin writes, Jourfold's
   detection, menu entry, strings in English and German, and a test; made in the Jourfold repository on the
   same branch name.
2. **Fixtures**: `every-template` (each built-in template once, with and without a trip), a photo book and a
   calendar production with pages, embedded templates; listed in PROJECT_FORMAT §8; the conformance suite
   and the generators cover pages, elements and embedded templates.
3. **Reference renders per output**: one exported book and one calendar, compared page by page on three systems.
4. **Free order** checked end to end: the `no-times` fixture becomes a book and a calendar, each exported as a
   PDF and compared with its reference, the way the 1.0 acceptance asks (ROADMAP).
5. **Screenshots**: the capture tool adds the Storyboard, the page editor, the export dialog and the import
   browser with the sample trip; README and its captions updated; before and after images on `pr-screenshots`.
6. **Samples**: a packed sample with tracks and a book production joins `samples/` (and so
   `samples/compat/0.3.0/` with the release).

## Acceptance

- Jourfold's "Open in Jourfin" opens the linked project, or offers to create one, on Linux and Windows.
- Every fixture passes the conformance suite; every built-in template renders as its reference.
- The README's screenshots show the 0.3 views in light and dark from the sample trip.
