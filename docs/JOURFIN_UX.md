# Jourfin Desktop UX v0.1

Jourfin shares Jourfold's character: calm, compact, information-dense without being cramped, travel-
oriented rather than designer-tool-oriented. It is not a general page layout program. It knows what a
trip is and uses that to do most of the work before the user touches a page.

## 1. Workflow

Three stages, visible as the three sections of the navigation sidebar, always reachable:

```text
Collect  →  Arrange  →  Produce
```

- **Collect**: the trip, media sources, tracks, the timeline, the map of everything.
- **Arrange**: storyboard (chapters and chosen photos) and the page editor.
- **Produce**: outputs and exports.

Creating a project asks two things: a name and the storage mode, portable (originals in the file, with
a size estimate as photos arrive) or linked (small file, originals stay at their sources), each explained
in two lines; the mode can be changed later. A new project from Jourfold then lands in Collect with the
trip already in place and asks for photos. A new empty project lands in Collect with "Add photos". "Build
a first draft" in Arrange creates a storyboard and an output from templates in one step; most users
should see a finished-looking book within a minute of adding photos and then improve it.

### 1.1 Ways of working

Jourfin is built for trips, but it must not insist on one. All of these are supported, in one interface,
with the same pages:

| Way | What exists | What Jourfin does | What stays quiet |
| --- | --- | --- | --- |
| Trip | TravelRepo trip, photos, maybe tracks | Timeline, calibration, chapters per day, map pages, suggested titles and photos | nothing |
| Photos with times | photos with timestamps, maybe GPS, no trip | Clustering into chapters, gazetteer titles, maps where positions exist | trip-only elements (plan, stays, legs) |
| Free order | photos, nothing else | Chapters are named groups; pages follow the order the user gives; templates, text, free placement, calendar | Timeline (present, empty), suggestions that need time or place, map region auto |

The third row is the "chaos book": a year of odds and ends, a themed album, a calendar from a shoebox of
scans. Nothing asks for a date; nothing invents one. When a trip, tracks or dates arrive later, the
suggestions appear, and like all suggestions they can be ignored.

Decided in review (15 Nov 2026): sidebar section headers are enough as the stage indicator and more may
be added; the media tray stays at the bottom of the editor (to be confirmed in real use); the timeline
lanes as drafted.

## 2. Shell

The shell is Jourfold's, so the two apps feel like sisters. Where this document says "as Jourfold", the
Jourfold implementation (`ShellViews.cs`, `Dialogs.About.cs`, the trip library) is the reference, and
Jourfin's tokens, radii and spacing are the same values.

```text
Navigation sidebar (236) | Main workspace | Inspector (384)
```

### 2.1 Sidebar

Top to bottom, as Jourfold's:

- Lockup: the mark, the "Jourfin" wordmark and the version in small muted type ("v0.1.0").
- Project switcher: a square avatar with the project's initials on a soft colour, the project title, a
  subline ("4 outputs · 412 photos"), a chevron. The menu lists recent projects, "Open…", "New project…"
  and "Close project" (back to the start screen).
- Search field "Search… Ctrl K": the command palette.
- Sections with uppercase headers: **Collect** (Trips, Photos, Sources, Tracks, Timeline, Map),
  **Arrange** (Storyboard, Pages), **Produce** (Outputs, followed by one indented line per output in the
  project with its coloured kind mark, title and kind; clicking opens it in Pages). Items carry count
  pills where a count helps (photos, trips, tracks, outputs). The Timeline item is always present;
  without anything to line up it shows "empty" instead of a count.
- Bottom: the problems indicator ("2 things to check", highlighted like Jourfold's Inbox), a two-line
  status ("Saved · portable file" / "1.8 GB in one file", or "linked file" / "Originals stay in their
  folders"), and Settings. Collapsible to icons.

### 2.2 Header

Two lines, as Jourfold's trip header:

- Line 1: the project title; a soft chip for the linked trip and variant ("Spring in Japan · Main plan ▾",
  with the trip menu: update from trip, change variant, open in Jourfold, link another; "3 trips ▾" when
  several; a dashed "No trip · link one" when none). Right: the assistant indicator (a dot and "Assistant
  connected" when an MCP client is attached, nothing otherwise), the bell, "Open in Jourfold" (one trip:
  opens it; several trips: a menu of the trips, with the trip of the current selection first and as the
  default), the export
  menu icon, the primary "+ Add" (quick add: photos, page, chapter, output; Ctrl+N) and the "···" menu.
- Line 2: metadata in small type with icons: dates, zone, a "Sample" pill for sample projects, the save
  state with a check icon ("Saved · portable file"), and the trip state ("Trip up to date", "Trip changed ·
  updated just now" after a new version arrived, "Jourfold has changes not in a version yet · Use them
  now" while Jourfold's working tree differs, or "Trip changed · Update" when following is off).

Below the header, the workspace starts with a toolbar row on the app background, like Jourfold's
Timetable | List | Map bar: a segmented control where the page has views (Photos: Grid | List | Map;
Timeline: Days | Cameras | Whole trip; Pages: the output being edited, each kind with its coloured mark),
a short status text, and the page's actions on the right. Kind marks appear wherever a kind is named;
the app mark in the sidebar never changes with the output (BRAND.md, "Kind marks").

### 2.3 Bell

The bell is Jourfold's reminders bell with Jourfin's content: **Things to check** (the problems list,
each with Show, Later and Done; errors that block an export are marked with an icon and the words
"Blocks export", never colour alone) and **Working** (background work: scans, imports, renders, exports
with progress; finished exports with Open and Show in folder). The count badge shows the number of
things to check. A finished export also becomes a system notification when Jourfin is in the
background, controlled by the same setting as Jourfold's desktop notifications. Without a trip there are
no reminders; the list is simply shorter.

### 2.4 Inspector

Docked right, 384 px, collapsible, as Jourfold's: a soft icon square, an uppercase type label ("PHOTO",
"CHAPTER", "CAMERA", "MONTH") with a subtitle, "···" and close; the title; a segmented tab strip
(Details | Caption | Used in for a photo; Layout | Image | Caption on the canvas; Clock | Photos for a
camera); then sections with uppercase labels. On the canvas it is where precise values live (position,
size, rotation, crop, perspective, font, binding).

### 2.5 Editor strip

Bottom strip in Arrange: the media tray (chapter's photos, unplaced photos, whole library) above the page
filmstrip. Decided for now; to be confirmed in real use.

### 2.6 Start screen

Jourfin opens, like Jourfold, with a library: a top bar with the lockup, "Search projects", Settings,
"Open" and "+ New project"; the headline "Your projects" with the line "Each project is one file on this
computer. Nothing is uploaded unless you export and share it."; a filter (All | Recent | From a trip);
project cards with a cover from the project's photos, the kinds it holds as pills, trips and photo count,
storage mode and size, last opened, and a warning line when originals are missing; a "New project" card
with "Blank" and "From a Jourfold trip" (lists Jourfold's trips when Jourfold is found). When Jourfin was
started from Jourfold with a trip, a bar offers to create the project for it.

### 2.7 About and Settings

The About dialog is Jourfold's: the mark, the name, "Version 0.1.0 “Code Name”, build <commit>", a
tagline; cards for Jourfin (license, Website, Read license, Source code, Version history), TravelRepo
(SDK and format version, license, source), Jourfold (version found, or "not found"), Tools and data
(ffmpeg found or bundled, Natural Earth, fonts) and Open-source components with Notices; the OS and
runtime line; Copy details and Close. Code names follow Jourfold's rule with sea creatures
(docs/RELEASES.md §6). Settings is Jourfold's dialog with a left navigation (§8) and "About Jourfin" at the bottom
left.

Command palette with Ctrl+K as in Jourfold; every command has an id and can be remapped.

## 3. Collect

### Trips
The linked trips (title, dates, variant, commit, last change and what it touched), each with "Follow"
(Versions, the default: each version created in Jourfold arrives within seconds as one undoable step;
Every change; Off), the notice and button for unsaved Jourfold changes, "Update from trip" when following
is off, "Change variant", "Open in
Jourfold" and "Unlink", and "Link a trip" to add another (a calendar for a year links several). "Link a
trip" has three tabs: a local folder, Jourfold's trips (from Jourfold's library when Jourfold is found),
and from 0.7 GitHub (sign in, or "Use Jourfold's sign-in"; search as in Jourfold; the clone stays
read-only in Jourfin's cache). Without any trip: an explanation of what a trip adds.

### Words
In the interface, the things inside a project are called by what they are: photo book, slideshow, video,
calendar. Together they are "Outputs". The `.jourfin` file is the project. Nobody sees "production".

### Photos (the library)
The first thing under Collect: the photos and videos that are in the project, as a grid with time,
place, camera and "used in" (book, slideshow, …) badges, a badge for videos (with length), motion photos
and 360° items, filters and sorting. Only imported media is here.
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

As built in 0.3 (T07): "Browse sources" (Photos toolbar, the Add menu, and right after adding a folder
source, which no longer imports the whole folder) scans the folder sources into the catalogue in the local
cache with progress, showing what was known at once. Filters: "Suggested for the trip" (its days, within
25 km of its places, what the library lacks; the default with a trip), dates, a trip place or all of them
with a radius, camera, source, kind, and hiding what is imported. Everything that passes is selected at
first; tiles toggle; "Import N" brings in the selection.

Added in the gap round: a rating filter (favourites, or at least one to five stars; a server favourite
counts as five), a small map below the place choice where a click (or Enter at the cross) picks a point to
search around, and the order "Best first" (the default with a trip) or "By time". Best first ranks stars and
favourites, nearness to a trip place, a known time and position, and puts the repeats of a burst (the same
camera within three seconds) behind the first; each tile names why ("rated, near a trip place").

### Sources
List of sources with health (reachable, items, last scan), add source (Folder, Immich; more via registry),
re-link when missing, rescan.

### Tracks
The project's tracks with kind, time span, distance, ascent and a small map; below them the recordings that no
track uses yet. Import by dropping any number of files (several consecutive files of one device are offered as
one joined track). Opening a track opens the **track editor** (TRACKS.md §4): parts and filters on the left,
the map with photos chosen by selectors in the middle, the elevation or speed profile below with a shared
range selection, tools to cut, keep, split, join, draw, add legs and move points, and the statistics in the
inspector. A recording can be assigned to a camera as a calibration helper.

### Timeline
The heart of Collect when there is a trip or timed photos, and an empty page otherwise. A horizontal time axis across the trip's days with three lanes: schedule items (from
the trip), tracks (coverage bars with gaps), photos (density). Clicking a day shows that day's map with
measured/interpolated/inferred path styling and photo markers, and a list of cameras with their clock
offset and basis. From here the user calibrates a camera ("This photo was taken here"), anchors photos,
and sees unplaced photos.

Without times (no trip, no timestamps, no tracks) the page shows one calm empty state: what the timeline
would do, and three ways to get there (link a trip, add tracks, set dates for a chapter), none of them
required. It never blocks Arrange or Produce.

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

By keyboard: Alt+← and Alt+→ move the focused photo to the chapter before or after ("Not sorted yet" is the
last column), Alt+↑ and Alt+↓ move it within its chapter, Delete takes it out of the chapter. Each chapter's
menu renames, confirms the suggestions as the person's, moves it, merges it with the next one and removes
it; a photo's menu splits the chapter there. "Build a first draft" makes or updates the first photo book:
a cover, per chapter an opener and photo pages (three photos a page), and the trip summary when there is a
trip or a track. Draft pages have ids derived from their place, so a later draft rebuilds pages nobody
edited and keeps edited ones and pages added by hand; it is one undo step.

Removing a photo from a page or a chapter never removes it from the library; the tray's "Not used yet"
filter shows what is still in the pool.

Free order: without a trip or times, chapters are plain named groups ("Faces", "Food", "Blue things")
with a "Not sorted yet" column holding everything else; the order of photos in a chapter is by hand or by
file name, and "by time" is offered only when times exist. Suggested titles and boundaries do not appear;
"Build a first draft" still works and lays the chapters out in the given order.

### Pages (editor)

As built in 0.3 (T06): the page at its aspect drawn by the scene renderer, a ruler, the safe area dashed,
zoom (fit, in, out), element frames to click or Tab to. Keys on a focused element: arrows move (Shift 10,
Ctrl 0.1), Alt+arrows resize, [ and ] turn (Shift 15°), M mirrors, Enter crops a photo (arrows pan, + and −
zoom, 0 fills the frame, Enter or Escape finishes) or edits a text in place (Ctrl+Enter keeps it), Delete
removes, Escape deselects. Dragging moves and snaps to the page, the safe area and other elements; the
corner handle resizes. The inspector has every value as a number, the photo swap, the still's frame, the
360° view, the text with its font, size, weight, alignment and bindings (shown as chips), and the map's
style, layers and fit. The filmstrip opens, moves, duplicates and removes pages; "Change layout" and "Add
page" open the template gallery filtered by the production's aspect; "Reset to template" puts moved
elements back. Every change is one undo step and marks the page edited, so drafts keep it.

Added in the gap round: Ctrl+G groups the selected elements, Ctrl+Shift+G ungroups; a click on a member
selects its group (Ctrl+click picks one alone), and the group moves and scales as one box. Dragging snaps
to edges and centres of the page and the other elements and to the same gap as between the two neighbours
before it, and shows these as guides. The media tray above the filmstrip offers the chapter's unplaced
photos, then the library's; a photo dragged onto a frame replaces its photo, onto the page it becomes a new
one, and Enter or a click places the focused one. Pages are dragged in the filmstrip. Enter (or a double
click) on a map adjusts its region in place (drag or arrows move, wheel or + and − zoom, 0 fits the content
again), on a 360° photo its view (drag or arrows turn, wheel or + and − change the field of view). The font
chooser lists the bundled fonts, the project's font files and this computer's fonts in groups, with "Add a
font file…" below it.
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
- Videos and motion photos: a frame picker (scrub, step by frame with the arrow keys) for the still; in
  slideshows and videos a trim bar for start and end, volume (muted by default) and speed. "Use as video"
  on a motion photo plays its clip.
- 360°: a view switch (flat, panorama strip, little planet); in flat view drag to look around and zoom to
  change the field of view, with yaw, pitch, roll and field of view as numbers in the inspector. In
  slideshows and videos the view can get keyframes at the current time.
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

General (language, theme, density, reduced motion), Sources (defaults, Immich servers), GitHub (account,
App, cache, disconnect; from 0.7), Maps (online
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
labels tested in the inspector and export dialog; place names like Hamburg and Te Whanganui-a-Tara in captions.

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
