# T11 Calendar

Branch: `0.3/t11-calendar`. Depends on: T04 (T06 for editing). Read: `docs/OUTPUTS.md` §4a, the mockup
`Calendar`, `docs/PROJECT_FORMAT.md` §3.6 (calendar settings, `calendar_grid`).

## Goal

A photo calendar for a year of trips comes out of the same library and the same PDF path as the book.

## Scope

1. **`calendar_grid` element**: month or week, localized day and month names, week start, optional week
   numbers, marks (birthdays, free text) with the theme's styles.
2. **Templates and presets**: cover, month page with one photo and a grid, month page with several photos,
   week page; A3 and A4 portrait and landscape and square with a hanging-strip margin.
3. **Month and week layouts** switchable, rebuilding pages and keeping each month's photos where possible.
4. **Month strip** in the editor to assign photos per month, with a per-trip filter of the library and
   "spread the chosen photos over the months"; no guessing which photo suits which month.
5. **Export** through the photo book's PDF path with its diagnostics.

## Acceptance

- A calendar for 2028 in German starts its weeks on Monday with week numbers and renders as reference pages.
- Switching from month to week layout and back keeps the photos of each month.
- Without a trip, without times and without GPS, a folder of photos becomes a calendar PDF: the person picks
  the year and the photos per month by hand; nothing asks for a date the photos do not have (the `no-times`
  fixture, a reference render).
