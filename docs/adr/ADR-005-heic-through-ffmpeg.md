# ADR-005: HEIC pixels through the bundled ffmpeg

Status: accepted (0.2, task T02; the decoding itself lands with T03).

## Context

Phones store photos as HEIC. Jourfin needs their metadata at import and their pixels for thumbnails, the
editor and exports, on Windows, macOS and Linux alike (docs/MEDIA_SOURCES.md §2, task T02). SkiaSharp decodes
JPEG, PNG, WebP, GIF, BMP and some TIFF, but HEIC only where the system offers a codec; Linux has none without
libheif, and Windows needs a store extension.

## Decision

- Metadata (time, offset, camera, GPS, size, orientation) is read from HEIC by MetadataExtractor, like every
  other format, so HEIC photos import fully in T02 and take part in the timeline.
- Pixels come from the pinned ffmpeg that every package bundles from T03 on (docs/OUTPUTS.md §4), through
  `IVideoDecoder`'s still-frame call: ffmpeg 7.1 reads HEIF image items, including grids and rotation. One
  decoder on all three systems means one result, which the reference renders need.
- Until T03 lands, a HEIC item has no thumbnail; the grid shows its placeholder and the item is otherwise usable.

## Alternatives

- **System codecs** (Windows Imaging Component, macOS ImageIO): fast, but Linux would need libheif from the
  distribution, and results would differ per system.
- **libheif through a native package**: another native dependency per runtime with its own licence notices,
  for one format ffmpeg already covers.
- **A managed HEVC decoder**: none mature enough exists.

## Consequences

HEIC thumbnails cost one ffmpeg process per image at import; the import runs them in parallel and caches the
result. Builds from source without ffmpeg say in one line that HEIC previews need ffmpeg (T03).
