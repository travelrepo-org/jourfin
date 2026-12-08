# Changelog

All notable changes to Jourfin. Generated from `docs/releases` by `python eng/changelog.py`; do not edit by hand.

## 0.3.0 “Kinetic Koi” – 2026-12-07

### Highlights

- A trip, your photos and your tracks become a print-ready photo book: Jourfin suggests chapters and their photos, lays out a first draft from templates with maps and elevation profiles, and you change any page by hand before you export the PDF.
- Photo calendars with a page per month or per week, the photos you choose for each month, names in your language and week numbers if you like, also from a folder of photos without any dates.
- Photos come from folders or your own Immich server, browsed and filtered before anything is imported, and an AI assistant can build pages through MCP while you watch: its changes appear in the window and you can undo them.

### Changes

- The page editor places, crops, turns and mirrors photos, groups elements, shows spacing guides, takes photos from a tray and pages by dragging, and does all of it with the keyboard too; maps and 360° views are adjusted inside their frame.
- The PDF has trim and bleed boxes, optional crop marks, a cover file with the spine from the preset, versions for home printing and for screens, and tags with the description of every photo; photos too small for their frame are named before the export.
- Maps for print: country outlines and a minimal style offline, a detailed street map from OpenFreeMap only after you allow it, and a tilted map with the route lifted by its height.
- The import browser shows what your sources hold, with the trip's days and places suggested, filters by date, place on a map, camera, stars and favourites, and the best photos first.
- Fonts: the bundled ones, your computer's, or a font file you add to the project so the book looks the same everywhere.
- Linked originals that were edited or moved are noticed when a project opens, with "Use the new version" and "Re-link".
- Started from Jourfold with a trip, Jourfin offers the project that already links it.
- Files from Jourfin 0.2 open as they are. Jourfin 0.2 opens files from 0.3 and keeps groups, tilted maps and week pages, but forgets a calendar's week numbers when it saves.

## 0.2.0 “Bright Beluga” – 2026-12-06

### Highlights

- A project now gathers what a trip left behind: photos and videos from folders, the trip from Jourfold with its days, places and journeys, and recordings from GPX, FIT, TCX, KML, GeoJSON, Dawarich, OwnTracks and Google location history.
- The track editor turns recordings into the route you want: join a pile of one-minute files, cut out the bus ride, trim the lunch break, draw a late start along your photos or add a flight, and watch distance and height change as you go. The recordings themselves never change.
- Every photo gets its place: Jourfin finds a camera that stayed on home time and corrects it, puts photos without GPS on the track or at the planned place, and shows the trip day by day on the Timeline and as a whole on the map.

### Changes

- A linked trip follows new versions from Jourfold within seconds, or waits until you update it; the Trips page says when the trip folder is missing.
- Videos get a poster frame, motion photos and Live Photos keep their clip, and 360° photos are recognised.
- Maps work offline everywhere. A detailed OpenStreetMap background for the editors comes only when you turn it on, and the switch says what is sent and to whom.
- The same walk recorded by a watch and a phone is noticed: the more precise recording is used and the other kept as a reference.
- Long histories such as Google location history are imported only for the days you choose, each day cut in the time zone the trip was in that day; the history file itself never enters the project.
- Every tool of the track editor and placing photos on the map also work with the keyboard alone, and screen readers announce the selected stretch.
- Files from Jourfin 0.1 open and are updated when saved. Jourfin 0.1 opens a file with tracks read-only and says why.

## 0.1.0 “Golden Grouper” – 2026-11-20

### Highlights

- A Jourfin project keeps photo books, slideshows, videos and calendars from one shared library in a single .jourfin file. It keeps what it does not know, so a file from a newer Jourfin survives being saved by this one.
- The window works like Jourfold's: a library of your projects, chapters and outputs in the sidebar, the command palette with Ctrl+K, light and dark, English and German.

### Changes

- Projects are either portable, with the photos inside the file, or linked to the folders the photos are in.
- Every change can be undone, and the project saves itself. Saving never leaves a half-written file, and a project open in one window opens read-only in another, which says who has it.
- The jourfin command creates, inspects and checks projects, also as JSON for scripts.
- Install with one command on Linux, macOS and Windows. Jourfin looks for new versions once a day and shows what is new after an update.
