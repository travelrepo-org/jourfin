# Jourfin Desktop UX v0.1

Jourfin shares Jourfold's character: calm, compact, information-dense without being cramped, travel-
oriented rather than designer-tool-oriented. It is not a general page layout program. It knows what a
trip is and uses that to do most of the work before the user touches a page.

## 1. Workflow

Three stages, visible as the three main sections of the navigation sidebar, always reachable:

```text
Collect  →  Arrange  →  Produce
```

- **Collect**: the trip, media sources, tracks, the timeline, the map of everything.
- **Arrange**: storyboard (chapters and chosen photos) and the page editor.
- **Produce**: productions and exports.

Creating a project asks two things: a name and the storage mode, portable (originals in the file, with
a size estimate as photos arrive) or linked (small file, originals stay at their sources), each explained
in two lines; the mode can be changed later. A new project from Jourfold then lands in Collect with the
trip already in place and asks for photos. A new empty project lands in Collect with "Add photos". "Build a first draft" in Arrange creates a storyboard and
a production from templates in one step; most users should see a finished-looking book within a minute of
adding photos and then improve it.

## 2. Shell

```text
Navigation sidebar | Main workspace | Inspector
```

- Sidebar: project title, Collect / Arrange / Produce sections with their pages, and at the bottom the
  problems indicator and settings. Collapsible to icons.
- Workspace: the current page's content.
- Inspector: properties of the selection; docked right, collapsible. On the canvas it is where precise
  values live (position, size, rotation, crop, perspective, font, binding).
- Bottom strip in Arrange: the media tray (chapter's photos, unplaced photos) and the page filmstrip.
- Command palette with Ctrl+K as in Jourfold; every command has an id and can be remapped.

## 3. Collect

### Trips
The linked trips (title, dates, variant, commit), each with "Update from trip", "Change variant", "Open in
Jourfold" and "Unlink", and "Link a trip" to add another (a calendar for a year links several). Without
any: an explanation of what a trip adds.

### Words
In the interface, the things inside a project are called by what they are: photo book, slideshow, video,
calendar. Together they are "Outputs". The `.jourfin` file is the project. Nobody sees "production".

### Photos (the library)
The first thing under Collect: the photos and videos that are in the project, as a grid with time,
place, camera and "used in" (book, slideshow, …) badges, filters and sorting. Only imported media is here.
A photo can be dragged from here onto pages, chapters or the map. Removing a photo from the library is
offered only when nothing references it; otherwise the menu says "Used on 3 pages in Spring in Japan
(book) and 1 scene in the video" and offers to show them.

**Import** opens the browser over all sources: every photo and video the configured folders and servers
have, with filters for date range (the trip's dates preselected), place with a radius (from a map click
or a trip place), camera, source, kind, rating, and a "Suggested for this trip" filter that ranks by the
trip's days and places. Already imported items are marked. Selecting and importing copies them into the
library (and their originals into a portable project) and returns to the library view. Nothing enters
the project by browsing alone. Files dropped onto the library or a page, pasted, or picked with a file
dialog are imported directly under the implicit source "Added files".

### Sources
List of sources with health (reachable, items, last scan), add source (Folder, Immich; more via registry),
re-link when missing, rescan.

### Tracks
Imported tracks with device, time span, distance, point count; a small map preview; import; assign a track
to a camera as calibration helper.

### Timeline
The heart of Collect. A horizontal time axis across the trip's days with three lanes: schedule items (from
the trip), tracks (coverage bars with gaps), photos (density). Clicking a day shows that day's map with
measured/interpolated/inferred path styling and photo markers, and a list of cameras with their clock
offset and basis. From here the user calibrates a camera ("This photo was taken here"), anchors photos,
and sees unplaced photos.

### Map
The whole trip on one map, style switchable, with the same provenance distinction. Hover shows photos at
a point; drag a photo from the tray onto the map to place it manually.

## 4. Arrange

### Storyboard
A column per chapter: title, dates, suggested photos (with the reason on hover), chosen photos, map region.
Drag photos between chapters, merge and split chapters, rename, reorder. Suggested titles and boundaries
show a small "suggested" marker until the user confirms or changes them. "Rebuild suggestions" with
options (photos per chapter, variety vs. chronology, prefer rated) never touches what the user chose,
removed, renamed or moved.

Removing a photo from a page or a chapter never removes it from the library; the tray's "Not used yet"
filter shows what is still in the pool.

### Pages (editor)
The canvas with the current page or spread at true aspect ratio; zoom and pan; rulers in mm or px; snap to
grid, guides and other elements; smart spacing guides. Filmstrip below with page thumbnails, drag to
reorder, add page from template gallery, duplicate, delete.

Element handling:
- Select, multi-select, group. Move by drag or arrows (1 unit; Shift 10; Ctrl fine). Resize from handles
  with aspect lock. Rotate with a handle or the inspector. Mirror. Crop mode: double-click a photo to pan
  and zoom the image within its frame; crop handles on the frame. Perspective mode: drag corners for the
  3D tilt, reset button. All equivalents in the inspector as numbers, so everything works by keyboard.
- Templates: "Apply template" re-lays the page; elements the user moved are kept unless they choose
  "Reset to template". Switching template keeps the photos by slot preference.
- Text: inline editing on the canvas with the font chooser listing project fonts and system fonts
  (grouped; system fonts carry a note that they are not copied into the file and will be substituted on
  other computers, with "Add a font file" right there). Bindings are
  inserted from a menu ("Chapter title", "Day number", "Place of photo") and show as chips while editing.
- Map element: style, region (auto/fixed/follow), layers toggles, provenance styling toggle, label
  language. Edits to the region are drag and zoom on the element itself.
- Time (slideshow and video): a duration field per page, motion pattern per photo, transition per page;
  a timeline ruler shows total time; a "preview from here" plays the production in a window with the real
  renderer.

### Presentation mode
Full-screen playback of a slideshow or video production inside Jourfin, with keyboard controls, for
showing a slideshow on the TV without exporting.

## 5. Produce

Productions list (kind, preset, theme, pages, duration, last export); a project can hold several of each
kind, all sharing the library and storyboard. New production from storyboard with kind and preset;
convert a production into another kind ("Make a video from this book") by remapping pages to the other
kind's templates where aspects differ. Calendar productions have a month/week switch and a month strip
to assign photos. Export per production with the diagnostics
list (OUTPUTS.md §5), privacy options and progress.

**Preset editor**: a form for page size, bleed, safe margin, spine formula, cover wrap and notes that
saves a preset file to the user templates folder; import and export of preset files; a preset made here
is offered in every project. Jourfin ships generic sizes and home printing only.

## 6. Quick add and palette

Ctrl+K: commands, pages, chapters, photos by caption, templates. Quick actions: "Add map page for day 3",
"New chapter from selection", "Export photo book".

## 7. Warnings

A problems list, like Jourfold's, with stable codes: uncalibrated camera, photos without time, photos
below print resolution on a page, missing fonts, missing originals (linked mode), unplaced photos, maps
using an online style without attribution room. Never color alone; icon and text.

## 8. Settings

General (language, theme, density, reduced motion), Sources (defaults, Immich servers), Maps (online
styles opt-in, providers, cache size), Video (ffmpeg path, default preset), Fonts (bundling policy),
Privacy (default export options), Advanced (data folder, logs, template folders, show ids).

## 9. Export dialog

One dialog per output with: target, preset summary, diagnostics (errors block, warnings inform), privacy
options, estimated size and duration, Start. Progress with page number and cancel; result with Open,
Show in folder, and Export another format.

## 10. Keyboard and accessibility

Full keyboard access including canvas editing; focus visible; element names announced ("Photo 2 of 3,
Fushimi Inari, 120 by 80 millimetres"); live region for progress; text scaling; high-contrast tokens;
reduced motion disables canvas animations and presentation transitions become cuts.

## 11. Localization

English and German complete; strings in `Jourfin.UI/Strings/{en,de}.json` with parity tests; long German
labels tested in the inspector and export dialog; place names like Aachen and Whakarewarewa in captions.

## 12. Platform behavior

As Jourfold: system title bar behaviour, platform file pickers (portals on Linux), GNOME and KDE respected,
Windows 11 conventions, macOS menu bar with standard items. `.jourfin` opens Jourfin by double-click;
`jourfin://` links are reserved for the Jourfold handoff.

## 13. Multiple windows

One project per window; several windows allowed. Write ownership per file: a project open in one window is
read-only in another, with a note.

## 14. Undo and redo

Everything, including assistant changes and template rebuilds, in one history with human labels ("Moved
photo", "Assistant: added map page for day 3"). History is per window and not saved in the file.
