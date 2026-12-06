# Changelog

All notable changes to Jourfin. Generated from `docs/releases` by `python eng/changelog.py`; do not edit by hand.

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
