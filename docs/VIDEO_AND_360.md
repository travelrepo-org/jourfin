# Videos, motion photos and 360°

Decided on 2026-11-18 (OPEN_QUESTIONS #33 to #37). Videos are not only an output: a video in the library
can appear on any page. 360° photos and videos can appear as a flat view, a panorama strip or a little
planet, and in slideshows and videos the view can move.

## 1. What the library holds

| Item | How it is recognised | Stored as |
| --- | --- | --- |
| Video | container type | `kind: video` with duration, dimensions, frame rate, whether it has sound |
| Motion photo (Samsung, Google), Live Photo (iPhone) | Samsung and Google: the video embedded in the JPEG or HEIC (`MotionPhoto` XMP with the container directory). iPhone: the photo and the `.MOV` that share a content identifier, or failing that a base name and a capture time within a second | **one** item, `kind: photo`, with a `motion` block: the clip as its own asset, its duration and where in the clip the photo sits |
| 360° photo | XMP `GPano:ProjectionType = equirectangular` | `projection: equirectangular` with the initial view from `GPano` (heading, pitch, roll) |
| 360° video | spherical video metadata (Spherical Video V2 `sv3d`, or V1 XML) read through ffprobe | `projection: equirectangular` with the initial view |

Detection is a suggestion like everything derived (AGENTS.md). A file with a 2 : 1 aspect ratio but no
metadata is suggested as 360° with low confidence and shown with a "Treat as 360°?" choice; the user can
switch any item between flat and 360° in the inspector, and that override survives re-import.

Only finished (stitched) equirectangular files are read. Camera raw files with two fisheye images (DJI
Osmo 360 `.OSV`, Insta360 `.insv`/`.insp`, GoPro Max `.360`) are recognised by their extension and listed
in the import browser with one line saying they need exporting from the camera's app first (DJI Mimo or
DJI Studio, Insta360 Studio, GoPro Player). Stitching them in Jourfin is an idea, not planned.

The motion clip of a motion photo is one item with the photo: it is imported, moved, rated and removed
together with it. "Use as video" on such an item places its clip as a video element; nothing is split.

## 2. On pages

A video or a motion photo can be placed in any photo slot. What a page shows depends on whether its
production has time.

| Production | A video | A motion photo | A 360° photo or video |
| --- | --- | --- | --- |
| Photo book, calendar, slideshow PDF | a still: any frame, chosen in the inspector with a frame picker; default the frame a third in | the photo itself; another frame of the clip can be chosen | flat view, panorama strip or little planet (below) |
| Slideshow (HTML and presentation mode) | a clip: start, end, volume, muted by default | the photo, or the clip on request | flat view; the view can move by keyframes |
| Video | a clip: start, end, volume, speed (0.25× to 4×) | the photo, or the clip on request | flat view; the view can move by keyframes |

Format terms (PROJECT_FORMAT §3.6): a `photo` element shows a still image and has `still` (the time in a
video or motion clip it takes its frame from) and `view` (for 360°). A `video` element plays a clip and
has `clip` (start and end in the source), `volume`, `speed`, `still` (the frame static outputs and
thumbnails show) and `view`. A slide or scene whose element is a `video` element has a duration of at
least the clip's length unless the user shortens it; `Prepare` reports a clip cut off by the page.

When a production is converted to another kind ("Make a book from this slideshow"), video elements become
photo elements showing their still, and photo elements of a video or motion photo become video
elements only when the user asks.

## 3. 360° views

All three views are projections of the same equirectangular source, chosen per element:

- **Flat** (`mode: flat`): what a normal camera would have seen in one direction. Yaw, pitch, roll and the
  field of view (20° to 120°) are set by dragging on the canvas (drag turns, wheel or pinch zooms) and as
  numbers in the inspector, so it works by keyboard (arrows turn by 1°, Shift by 10°; plus and minus change
  the field of view).
- **Panorama strip** (`mode: panorama`): the full 360° as a wide strip, with the horizon height and the
  vertical band (how much sky and ground) adjustable. Made for a spread or a long calendar strip; the
  heading decides where the strip starts.
- **Little planet** (`mode: planet`): the stereographic projection looking straight down (or up for a
  "tunnel"), with zoom and rotation.

The field of view means, per mode: flat, the angle across the frame (20° to 120°); panorama strip, the
height of the band (20° to 180°) around the horizon height given by the pitch, the strip starting at the
yaw heading behind the viewer; little planet, the angle from straight down to the frame's edge doubled
(120° to 340°; 180° puts the horizon at the edge, 270° about two fifths of the way out), looking up for a
tunnel when the pitch is positive. A 360° item without a view on its element shows a flat view of 75° in
its initial direction.

The element keeps the view; the library item keeps only its initial view. The rendering is a resampling
in `Jourfin.Rendering` (an SkSL shader that runs on the CPU raster backend too, so the canvas, the PDF and
video frames share it) at the output's resolution; `Prepare` warns when a flat view's field of view is
so narrow that the effective resolution falls below the print threshold.

**Moving view** (slideshow and video): a `view` can have keyframes (`at`, yaw, pitch, roll, field of
view, easing), so the view pans through a 360° photo or follows the action in a 360° video. Motion
templates may include view keyframes ("look around", "slow pan right"). A 360° video can keep its
recorded view direction or use the keyframes.

The interactive viewer in the HTML slideshow and exporting the result itself as a 360° video are ideas,
not planned (ROADMAP).

## 4. Decoding and sound

Video frames are decoded by ffmpeg behind `IVideoDecoder` in Core (implemented in
`Jourfin.Infrastructure`, like `IVideoEncoder`): one frame at a time for stills and thumbnails, a stream
of frames for clips. This makes ffmpeg a 0.2 dependency (thumbnails and poster frames at import) rather
than a 0.5 one; discovery and the pinned fallback move to 0.2 accordingly.

- The HTML slideshow embeds clips as H.264 MP4 files in `assets/` (and as data in the single-file
  option, with the size shown before export); the browser plays them with their volume.
- The video output mixes clip sound with the user's music at the clip's volume; ducking the music under
  clips is the later "ducking" item.
- Presentation mode inside Jourfin plays clips with sound. How Jourfin plays audio is decided in the 0.4
  slice and recorded as an ADR (candidates: decoding through the same ffmpeg and a small cross-platform
  audio output library).

## 5. Testing

- Fixtures use generated media only: a short ffmpeg `testsrc` video with a tone, a synthetic motion photo
  (JPEG with an embedded generated clip and the XMP), an iPhone-style pair, and an equirectangular test
  grid as photo and as video, each with metadata and one without. Real recordings are never committed.
- Render tests compare the three 360° views and stills at fixed times against references.
- Manual check with real devices, because metadata differs by maker: a DJI Osmo 360 export (the
  maintainer has one, so 360° is checked with it first), a Samsung motion photo and an iPhone Live Photo.
