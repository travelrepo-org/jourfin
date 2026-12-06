# T07 Library and import browser

Branch: `0.3/t07-library-import`. Depends on: nothing in 0.3. Read: `docs/MEDIA_SOURCES.md` §§1, 5, 6,
`docs/JOURFIN_UX.md` §3 (Photos, Sources), the mockup `Import`, AGENTS.md ("Suggestions, never verdicts":
the library as the pool).

## Goal

What the sources hold and what the project holds are kept apart: the person browses everything a source has,
filters it down to the trip, and takes in what they want; nothing leaves the library while a production uses it.

## Scope

1. **Source catalogue** in the local SQLite cache (MEDIA_SOURCES §5): items with metadata and thumbnails per
   source, scanned with progress and cancellation; browsing never changes the project.
2. **`IMediaSource` contract** as specified, with capabilities (Albums, TimeRange, Place, ServerThumbnails,
   Watch, Videos); the folder source and "Added files" behind it.
3. **Import browser**: filters by date range, place (place names and a radius around a point or the trip's
   places, computed locally), camera, source, kind, and "suggested for the trip" (its dates and places) as
   the default; select, preview, import with progress; raw-file hints (VIDEO_AND_360 §1).
4. **Library**: the "Not used yet" filter; reference-counted removal (refused while a page uses an item,
   naming the pages); a photo leaves the library only when no production references it.
5. **Tests** with temporary folders and generated photos along the sample trip.

## Out of scope

The Immich source itself (T08), watching folders for new files (later).

## Acceptance

- A folder of 2000 generated photos is catalogued with the window responsive and filtered to the sample
  trip's days and places in under a second.
- Removing a photo a page uses is refused with the page named; removing it from the page and then from the
  library works and is undoable.
