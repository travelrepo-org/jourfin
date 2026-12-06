# T03 Stills and 360° views

Branch: `0.3/t03-stills-360`. Depends on: T02. Read: `docs/VIDEO_AND_360.md` §§2–5, `docs/OUTPUTS.md` §2
(the effective resolution of a projected view).

## Goal

A video, a motion photo and a 360° photo can stand on a printed page: a chosen frame of a clip, and a 360°
photo as a flat view, a panorama strip or a little planet, all drawn by the same renderer.

## Scope

1. **Stills**: a photo element on a video or a motion photo shows the frame at its `still` (default a third
   into the clip for videos, the photo itself for motion photos), decoded through `IVideoDecoder` and cached
   by hash and time.
2. **360° projections** as one SkSL shader that runs on the CPU raster backend, so canvas, PDF and frames
   agree: flat view (yaw, pitch, roll, field of view 20°–120°), panorama strip (heading, horizon, band),
   little planet (zoom, rotation, "tunnel" upwards). Sampling at the target resolution.
3. **Effective resolution** of a view for the print diagnostics (a narrow field of view on a large frame).
4. **Commands** for the element's `still` and `view`, undoable and serializable; the view on the element,
   the initial view on the library item.
5. **Tests** with generated media: an equirectangular test grid as photo and as video, a synthetic motion
   photo and a `testsrc` clip; reference renders of each view.
6. **Manual check** with a stitched DJI Osmo 360 export (the maintainer's device), recorded in the pull request
   without committing the file.

## Out of scope

Moving views by keyframes and clip playback (0.4), raw dual-fisheye files (an idea, not planned).

## Acceptance

- The three views of the test grid match their references on three systems; straight lines of the grid
  stay straight in the flat view.
- A still chosen at 2.4 s shows that frame in the canvas and in the PDF.
- A flat view narrow enough to fall below 200 dpi in its frame reports it.
