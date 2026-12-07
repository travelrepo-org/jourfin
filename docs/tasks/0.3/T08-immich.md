# T08 Immich source

Branch: `0.3/t08-immich`. Depends on: T07. Read: `docs/MEDIA_SOURCES.md` §3 and §6, OPEN_QUESTIONS #49 and
#50, AGENTS.md ("Privacy": secrets), `docs/JOURFIN_UX.md` §3 (Sources) and §8 (Settings).

## Goal

Photos and videos on the person's Immich server come into a book without downloading them by hand: the
server is added once with a read-only key, the import browser shows what it holds by album, time and place,
and only what is imported is downloaded.

## Scope

1. **`Jourfin.Media.Immich`** implements `IMediaSource` against a pinned Immich API version: server address,
   key from `ISecretStore` (never in the project, the log or a file of Jourfin's), health check with the
   server version and the missing permissions named.
2. **Adding a server** (Settings → Sources and the Sources page): address, key, a test; the dialog says which
   reading rights to grant (assets and metadata, thumbnails, originals, albums) and that nothing is written.
3. **Enumeration** into the source catalogue: albums (one or several), a time range, and place by Immich's
   place names or by a radius computed locally from the GPS Immich reports; combinable; "suggested for the
   trip" as the default.
4. **Metadata**: EXIF times and positions as `measured` when they come from the file, as `inferred` when
   Immich derived them; camera names for clock calibration; Live Photos with their linked video as one item;
   videos and 360° items as from a folder.
5. **Thumbnails** from the server for browsing; **originals** downloaded only for imported items, hashed and
   stored as the storage mode says (portable: in the file; linked: the asset id as `source_ref`).
6. **Privacy**: nothing is sent but the queries and the asset ids; the Sources page says so; no request
   before the person adds a server.
7. **Tests** with a fake Immich over an HTTP handler (albums, search, thumbnails, originals, a missing
   permission, an older server); no network in CI. A manual check against a real server, recorded in the
   pull request without its address or photos.

## Out of scope

Noticing new photos in an album (0.6), Immich people (1.x).

## Acceptance

- With a fake server of 600 assets in three albums, the browser lists an album limited to the trip's days
  and places, and importing 50 downloads exactly those 50 originals.
- A key without the right to download originals is named by the health check before an import fails.
- The key never appears in the project, the log or any file Jourfin writes (checked by a test).
