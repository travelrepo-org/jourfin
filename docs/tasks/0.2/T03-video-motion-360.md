# T03 Video, motion photos and 360°

Branch: `0.2/t03-video-motion-360`. Depends on: T02. Read: `docs/VIDEO_AND_360.md` (all of it),
`docs/OUTPUTS.md` §4 (ffmpeg), `docs/MEDIA_SOURCES.md` §2, `eng/package.py` (the `FFMPEG` placeholder),
OPEN_QUESTIONS #33–37.

## Goal

Videos, motion photos and 360° photos and videos are ordinary library items: with poster frames, durations,
clips and projections, imported from the same folders as photos.

## Scope

1. **ffmpeg.** Discovery (setting, `JOURFIN_FFMPEG`, PATH, the bundled fallback) with a version check;
   `eng/package.py` downloads the pinned builds per runtime (URL and SHA-256 in `FFMPEG`) into `ffmpeg/` of
   every package; notices updated. Settings → Advanced shows which ffmpeg is used.
2. **`IVideoDecoder`.** Probe (duration, size, frame rate, sound, creation time, GPS, spherical metadata)
   and frames at a time, through ffmpeg as a process; cancellation; no temporary files left behind.
3. **Poster frames** for the grid and the inspector, cached like thumbnails.
4. **Motion photos.** Samsung and Google motion photos split into photo and clip; iPhone Live Photos paired
   with their `.MOV` by content identifier; one library item with `motion`.
5. **360°.** GPano XMP and spherical video metadata set the projection; an unmarked 2:1 image gets the
   "Treat as 360°?" suggestion, which the person can accept or reject (OPEN_QUESTIONS #33–37).
6. **Raw files.** DJI Osmo 360 `.OSV`, Insta360 `.insv`/`.insp` and GoPro `.360` are listed with the hint to
   export them from the camera's app first; nothing is imported.
7. **Photos page.** Video and motion badges with duration, a short preview on hover or Space, the inspector
   with the clip's details.

## Out of scope

Clips on pages and stills chosen per element (0.3), playback in slides (0.4), stitching raw files (idea).

## Acceptance

- Fixtures made with ffmpeg's `testsrc` and a tone, a synthetic motion photo, a synthetic equirectangular
  photo and video: imported with the right kind, duration, projection and poster frame on three systems.
- Without any ffmpeg, photos still import and videos say in one line that their frames need ffmpeg.
- The release packages contain the pinned ffmpeg and its licence.

## Assumptions while questions wait

The pinned ffmpeg builds are the GPL builds from BtbN for Linux and Windows and from evermeet or the
Homebrew bottle for macOS; Jourfin is GPL-3.0-or-later, so their licence fits.
