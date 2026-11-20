# T02 Media library

Branch: `0.2/t02-media-library`. Depends on: 0.1. Read: `docs/MEDIA_SOURCES.md` §§1, 2, 5,
`docs/PROJECT_FORMAT.md` §§1, 3.2, `docs/JOURFIN_UX.md` (Photos, Sources, the bell), `AGENTS.md`
("Suggestions, never verdicts"), the mockups `Main` and `Import`.

## Goal

Photos come into a project: from a folder source or by dropping, pasting and picking files, with their
metadata, hashed and deduplicated, with thumbnails, and visible on the Photos page. Import runs in the
background with progress in the bell.

## Scope

1. **Folder source.** `IMediaSource` for folders: root, include and exclude globs, recursion, no symlinks
   outside the root, change detection by time and size, health check. Re-link a missing root.
2. **Added files.** The implicit source for drag and drop, paste and the file dialog (OPEN_QUESTIONS #23):
   embedded in portable and linked projects unless the setting says otherwise.
3. **Metadata.** EXIF, XMP and IPTC with `MetadataExtractor`: capture time as wall time with offset when
   present (GEO.md §2), camera make, model and serial, GPS with accuracy, orientation, dimensions, caption,
   keywords as tags. HEIC on all three systems: decide between system codecs and a managed decoder, write an
   ADR, and make Linux work without extra packages if at all possible. RAW: sidecar JPEG or embedded preview.
4. **Hashing and duplicates.** SHA-256 of the original at import; the same bytes are one library item with
   several origins. Burst grouping as a suggestion.
5. **Cache.** `Jourfin.Infrastructure` SQLite cache in local app data: the source catalogue, metadata,
   thumbnails at two sizes. Deleting it loses nothing; it rebuilds.
6. **Import.** A job with progress, cancellation and resume after restart; reported in the bell's Working
   list; the commands `AddMedia` and `RemoveMedia` from 0.1 record it, so undo works.
7. **Photos page.** Grid, list and map toggles (the map view arrives in T09; until then it says so), sort by
   time or by name, multi-select, the inspector for a photo (details, caption, used in), keyboard navigation,
   "Not used yet". Fast with 5 000 photos (virtualised).
8. **Strings, screenshots.** en and de; README screenshot of the Photos page with synthetic photos; the
   capture tool fills the sample project with generated images.

## Out of scope

Videos, motion photos and 360° (T03), the import browser with filters (0.3), Immich (0.6).

## Acceptance

- 5 000 generated photos import in a minute on the CI machines (or a documented bound) and scroll smoothly.
- Importing the same folder twice adds nothing; a copy of one photo under another name is one item.
- Photos without EXIF time or GPS import and are usable (AGENTS.md, "Time and place are optional too").
- Deleting the cache and reopening the project shows the same library.

## Assumptions while questions wait

Thumbnails are JPEG at 256 and 1024 px on the longest side in the cache; the project file never contains
them.
