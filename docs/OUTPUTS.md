# Outputs

An output turns a production into something to hand over: a PDF, a folder with an HTML slideshow, an MP4.
Three ship first. The fourth must be a new project and a DI registration, nothing more.

## 1. Contract

```csharp
namespace Jourfin.Core.Outputs;

public interface IOutputFormat
{
    OutputId Id { get; }                       // "photobook", "slideshow", "video"
    OutputCapabilities Capabilities { get; }   // Time, Audio, Print, Interactive, MultiFile
    IReadOnlyList<PresetId> DefaultPresets { get; }
    OutputDiagnostics Prepare(Project project, Production production, OutputOptions options);
    Task<OutputResult> RenderAsync(Project project, Production production, OutputOptions options,
                                   OutputTarget target, IProgress<OutputProgress> progress,
                                   CancellationToken cancellation);
}
```

- `Prepare` is cheap and side-effect free: it lists what will be wrong (missing fonts, photos below the
  print resolution, maps without attribution, pages over duration, missing originals in linked mode)
  with severity, so the export dialog shows them before the long render.
- `RenderAsync` writes to `OutputTarget` (a file or a folder), reports progress with page numbers, and
  honors cancellation by leaving no partial file behind.
- Outputs render through `Jourfin.Rendering` only. They do not lay out anything themselves.
- Outputs are deterministic for the same inputs. Timestamps inside files (PDF creation date, MP4 metadata)
  are taken from `OutputOptions.Timestamp` so render tests can pin them.

Registration at the composition root (`Jourfin.Desktop`, `Jourfin.Cli`, `Jourfin.Mcp`):

```csharp
services.AddOutput<PhotoBookOutput>().AddOutput<SlideshowOutput>().AddOutput<VideoOutput>();
```

The export dialog, the CLI and the MCP `list_outputs` tool enumerate the registry; nothing else knows
the concrete formats.

The contract as implemented (`Jourfin.Core.Abstractions`): `Prepare(project, production, options)` returns
diagnostics; `RenderAsync(project, production, options, target, progress, cancellation)` returns the files
written and reports `OutputProgress(page, pages)`. `OutputOptions` carries `Timestamp`, `Screen`,
`CropMarks`, `MaxDpi` (300 print, 150 screen by default), `StripLocation` and `Language`. The registry is
`OutputRegistry`; `Jourfin.Application.Outputs.Exports` builds it for an open project.

## 2. Photo book (PDF)

`Jourfin.Outputs.PhotoBook`. Capabilities: Print.

- Vector PDF through SkiaSharp's `SKDocument` (text stays text, maps stay vector), images embedded at
  original resolution capped by a configurable maximum effective DPI (default 300 for print, 150 for
  screen).
- Presets: generic sizes only (A4 and A3 landscape/portrait, square 21 and 30 cm, US Letter) with 3 mm
  bleed and optional crop marks, plus home printing (borderless A4, no bleed, duplex page order). No
  print service measurements ship with Jourfin; people make and share them as preset files
  (TEMPLATES.md §6). Spreads as pairs of pages with the gutter respected by templates
  (`layout.gutter_safe`).
- Cover: a separate production page set with spine width computed from page count and the preset's
  paper (`spine_mm_per_page`).
- Color: sRGB in v1, with a diagnostic noting that print services may convert. CMYK/ICC profiles are a
  roadmap item.
- PDF tags: document title (shown as the window title), language, a structure tree with each photo as a
  figure with its description (the element's `alt`, else the item's alt text, else its caption) and each
  text as a paragraph, in drawing order, which is the page's reading order; map labels are marked as
  decoration (ADR-006). Fonts embedded (subset).
- Diagnostics: effective DPI per photo below 200 (warning) or 120 (error), text outside the safe area,
  missing fonts, inferred-position maps without provenance styling when the user disabled it (info).
- Option: "Remove location metadata" (strips EXIF GPS from embedded images), "Screen version" (smaller,
  no bleed, hyperlinks work).
- Files: the book block as `<name>.pdf` (pages with `/TrimBox` and `/BleedBox`, ADR-006); with a preset that
  has a cover, `<name>-cover.pdf`: back, spine (`spine_mm.base + per_page × block pages`) and front, with
  the wrap and bleed around and the title on a spine of 6 mm or more. A first page on the preset's cover
  template becomes the front cover. Home printing: no bleed, cover page kept in the block, an even page
  count for duplex. Screen version: no bleed, no cover sheet, 150 dpi.
- Diagnostic codes: `output.low-resolution` (warning below 200 dpi, error below 120), `output.view-resolution`
  (the same for a 360° view), `output.missing-original`, `output.missing-font`, `output.system-font`,
  `output.outside-safe-area`, `output.no-pages`, `output.srgb` (info).
- Videos and motion photos appear as a still (the frame the element names); 360° photos and videos as a
  flat view, panorama strip or little planet (VIDEO_AND_360.md). The effective-DPI check uses the
  resolution of the frame or of the projected view.

## 3. Slideshow (HTML and in-app)

`Jourfin.Outputs.Slideshow`. Capabilities: Time, Interactive, MultiFile (single-file option). Targets:
`html` (default) and `pdf`.

What a slideshow is in Jourfin: a self-contained, offline HTML page with one image per slide (rendered by
the same renderer at the chosen resolution) and video clips placed over it where a slide has a `video`
element (embedded H.264 MP4, played with their volume; a 360° clip or a moving 360° view is rendered to a
flat clip first), keyboard and touch navigation, optional autoplay with the
page durations, captions as real text for accessibility, and an optional music track. It opens in any
browser, can be put on a USB stick for grandparents, or uploaded to a static host. There is also a
**presentation mode** inside Jourfin that plays the same production full-screen with the same timing;
it uses the renderer live and needs no export.

- Output: `index.html` plus `slides/` and `assets/`; option "Single file" inlines everything as data URIs
  (up to a size the dialog states).
- Resolution presets: 1920×1080, 2560×1440, 3840×2160; the renderer rasterizes pages at exactly that size.
- Transitions: a CSS subset of the transition templates (cut, dissolve, fade, slide). Map-fly is not
  available in HTML and falls back to dissolve; `Prepare` says so.
- Accessibility: slides are a list with headings; captions and alt text in the DOM; controls focusable;
  autoplay off by default; respects `prefers-reduced-motion`.
- No external requests: fonts are rendered into the images; the page loads nothing from the network.
- **PDF target**: the same slides as a landscape PDF, one slide per page at the production's aspect, for
  viewing on a tablet or TV from any PDF reader and for sending by mail. Screen PDF (no bleed, hyperlinks
  and captions as text, alt text), rendered through the shared PDF writer in `Jourfin.Rendering` that the
  photo book also uses. Transitions and durations do not apply; `Prepare` says so.
- PPTX is a candidate for later.

## 4. Video (MP4)

`Jourfin.Outputs.Video`. Capabilities: Time, Audio.

- Frames rendered by `Jourfin.Rendering` at `fps` with page time `t` sampled per frame; motion templates
  animate crops and transforms; map `animate` draws tracks progressively with a moving symbol or image,
`follow` moves the region, a tilted map orbits or flies along, and an elevation profile's cursor moves in
step (TRACKS.md §5).
- Transitions blend consecutive pages over their duration.
- Video elements play their clip (start, end, speed) decoded through `IVideoDecoder`; 360° sources are
  projected per frame with the element's view and its keyframes (VIDEO_AND_360.md). Clip sound is mixed
  with the music at the element's volume.
- Encoding through ffmpeg as an external process (`IVideoEncoder`): frames are streamed as raw RGBA over
  a pipe, never written as thousands of PNGs. v1 presets: H.264 in MP4, yuv420p, 1080p (default) and 4K
  (2160p), CRF-based quality (Small, Balanced, High); H.265/HEVC in MP4 and VP9 in WebM as options when
  the ffmpeg build has the encoders (`ffmpeg -encoders` is parsed once and cached; the bundled fallback
  has them).
- Audio (v1): one or more audio files from the user, in order, trimmed to the video length, faded in
  and out per preset, loudness-normalized with ffmpeg's `loudnorm`; optional ducking is a later item.
  Jourfin ships no music; the dialog reminds that music needs a license for the intended use.
- ffmpeg discovery (0.2, T03): the path chosen in Settings → Advanced, then `JOURFIN_FFMPEG`, then the
  pinned build bundled with every package (`ffmpeg/`, from https://github.com/travelrepo-org/ffmpeg, a fork
  of BtbN/FFmpeg-Builds that publishes each build with its source), then an ffmpeg on the PATH; version 6 or
  newer. The bundled build comes before the system's so that decoding, HEIC and reference renders are the
  same everywhere; a system ffmpeg with hardware encoders can be chosen in Settings. Never shell
  strings; argument arrays, timeouts, cancellation that kills the process, stderr parsed only for
  progress lines (`-progress pipe:`), logs redacted of paths.
- Diagnostics: duration total, pages shorter than a transition, portrait photos in a landscape frame
  without a motion or background rule, missing audio file, ffmpeg not found or lacking an encoder.
- Determinism: frame rendering is deterministic; encoding is not bit-exact across ffmpeg builds, so
  render tests compare decoded sample frames with a tolerance.

## 4a. Photo calendar (PDF)

A calendar is a production kind, not a new file format: it renders through the photo book's PDF path with
calendar presets (A3 and A4 portrait and landscape, square, with a hanging-strip top margin) and
templates (cover, month page with one photo and a grid, month page with several photos, week page). The
`calendar_grid` element draws the month or week with localized names, the week start, optional week
numbers and user marks (birthdays, free text). Switching a production between month and week layout
rebuilds its pages from the templates, keeping the photos assigned to each month where possible.

Photo suggestion for a calendar is deliberately simple: the user chooses which photos go to which month;
the storyboard offers the library ordered by time or by place, and a "spread the chosen photos over the
months" helper distributes a selection. Jourfin does not guess that a beach photo suits December.

Calendars often span several trips (a year of holidays): a project links any number of trips, and the
month strip can filter the library by trip. v1 has month and week layouts; holiday sets, moon phases and
sunrise times are ideas on the roadmap, not planned work.

As built in 0.3 (T11): presets `jourfin.presets.calendar-{a3,a4}-{portrait,landscape}` and `calendar-square-30`
(3 mm bleed, no spreads, no cover file); templates `calendar-cover`, `calendar-month` (one to three photos
above the grid) and `calendar-week` (a photo above seven rows to write in), each with a `-wide` variant for
landscape sheets, all keeping a strip at the top free for hanging. `CalendarGridDrawer` draws months as weeks of
seven days and weeks as seven rows, with names in the calendar's language, its week start, optional ISO week
numbers, marks under their day, and Sundays in the accent colour and semi-bold. A week page belongs to the month
of its first day; the calendar's first month also gets the week that holds its first day. `CalendarPages`
rebuilds the pages for any settings (year, layout, week start, week numbers, language: the inspector's calendar
section) and keeps each month's photos: a month page shows up to three, week pages take them one a week. The
editor's month strip takes photos by dragging, or by Enter on a tray photo for the open page's month; a month's
menu takes one off; "Spread these photos over the months" spreads the library (or one trip's photos) in time
order, or in the library's order where there is no time, up to three a month. Calendars export through the photo
book's PDF path with its diagnostics. Nothing asks for a date: a folder of scans becomes a calendar
(`tests/Jourfin.Tests/Calendars`, reference pages in `References/calendar`).

## 5. Shared export UX

See JOURFIN_UX.md §9. Each export shows `Prepare` diagnostics grouped by severity, the estimated size and
duration, the privacy options, the target path, and a progress with cancel. After export: open the file,
show in folder, or start the next output from the same production.

## 6. Adding a format

1. New project `Jourfin.Outputs.<Name>` referencing Core and Rendering.
2. Implement `IOutputFormat`; declare capabilities honestly (the UI hides time controls for static
   outputs).
3. Add a `preset` template under `templates/presets/` for its sizes and durations.
3a. Ship a kind mark: a 110 × 110 coloured SVG in the family palette (see BRAND.md, "Kind marks"),
    converted with `eng/brand.py`. `IOutputFormat.MarkKey` names it. It appears in the sidebar's output
    list, the Pages toolbar, the Outputs page, "used in" badges and the export dialog; the app mark never
    changes with the kind.
4. Register it at the composition roots.
5. Add a reference render in `Jourfin.RenderTests`, a sample export in `samples/`, a section here, and
   the strings for its name and options in `Jourfin.UI/Strings`.
6. The MCP `list_outputs` and `export` tools pick it up from the registry.

Candidates: PPTX, printable calendar, EPUB, poster (single page at large format), GIF/WebP animation,
photo book service upload (a provider API, opt-in).
