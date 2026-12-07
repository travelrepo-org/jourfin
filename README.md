# Jourfin

Turn a finished trip into a photo book, a slideshow or a video. Jourfin reads a trip from the open
[TravelRepo](https://github.com/travelrepo-org/travelrepo) format, adds your photos, videos and GPS tracks,
merges them into one timeline, and helps you lay out pages with maps, pictures and text. It is the sibling of
[Jourfold](https://github.com/travelrepo-org/jourfold), the trip planner, and shares its look. Windows, macOS
and Linux. GPL-3.0-or-later.

Jourfin is at an early stage (0.3 “Arrange” in beta): the window, the project file and the command line work,
photos and videos come in from folders, by dropping them or from an Immich server, a trip from Jourfold links in
with its days, places and journeys, and recordings come in from GPX, FIT, TCX, KML, GeoJSON, Dawarich, OwnTracks
and Google location history. The track editor makes the route you want from them, and the Timeline gives every
photo its place on offline maps. The storyboard suggests chapters and photos, the page editor lays out a photo
book or a calendar from templates, and the export writes a print-ready PDF. An AI assistant can help through
MCP. Slideshows and videos come next, with 0.4 and 0.5 (docs/ROADMAP.md).

![The start screen with three projects](docs/screenshots/start.png)

![The Photos page: 24 painted sample photos in a grid, one selected, its time, place and camera in the inspector](docs/screenshots/photos.png)

![The Map page: the whole sample trip on the offline map, the flights from Frankfurt to Tokyo and back from Osaka as dashed arcs and the photos as small pictures in Japan](docs/screenshots/map.png)

![The Trips page: the sample trip Spring in Japan linked, with its dates, time zone, eight days, 18 places and five journeys, up to date, and a link to the track of its Kegon Falls walk](docs/screenshots/trips.png)

![The Tracks page: five recordings of a phone logger joined into one track, the walk at Kegon Falls from the trip, a walk in Nara Park from a watch with its distance and ascent, each with a small map, and the phone's duplicate of it kept as a reference](docs/screenshots/tracks.png)

![The Timeline: the days of the sample trip with the plan, the recorded tracks and the photos per day, and below the day in Nara with its map, the camera and its clock](docs/screenshots/timeline.png)

![The track editor: the hike to Kegon Falls with its parts, filters and the lunch break as a pause, the map, the elevation profile with the stretch around the lunch selected, and the tools for that range](docs/screenshots/track-editor.png)

![The Storyboard: a column per day of the sample trip with its suggested title and photos marked as suggested, the day's other photos to add below, and the chapter in the inspector](docs/screenshots/storyboard.png)

![The page editor: the third page of the first draft, three painted photos from the templates, the large one selected with its frame and handles, the safe area dashed, the photos still to place and the filmstrip of pages below, and the photo's frame, turn, crop and swap in the inspector](docs/screenshots/editor.png)

![A calendar for 2028: January's page with two painted photos above the month's grid, the months below with the photos each was given, the library to drag from, the pages in the filmstrip and the calendar's year, page layout, week start, week numbers and language in the inspector](docs/screenshots/calendar.png)

![A project with four outputs: photo book, video, slideshow and calendar](docs/screenshots/shell-light.png)

## What it will do

- **Start from the trip.** Open a trip you planned in Jourfold and get its days, places, stays and people as
  the skeleton of your book, slideshow or video. A trip is optional: a plain photo book from a folder works too.
- **Bring the pictures.** Import photos and videos from folders or an [Immich](https://immich.app) server,
  plus GPX tracks from a watch, phone or bike computer. Other sources can be added.
- **Tracks the way they should have been recorded.** Join a recording split into many files, cut out the
  lunch break or the bus ride home, retrace a start you missed along your photos, or draw a flight or a ferry
  that was never recorded. GPX, FIT, TCX, KML, GeoJSON, Dawarich, OwnTracks and Google location history; the recordings themselves
  never change.
- **One timeline.** Photo times, track points and the trip's schedule are merged into one timeline with
  positions. Photos without GPS get a position from the track or the trip, marked as estimated. A camera clock
  in the wrong time zone can be corrected once for all its photos.
- **Videos, motion photos and 360°.** A video gives a still for the book and a clip for the slideshow or
  video; motion photos keep their clip; 360° photos and videos become a flat view, a panorama strip or a
  little planet, and the view can move in slideshows and videos.
- **Maps in several styles.** Country outlines with the route, a coloured map, a minimal line, the whole trip
  or one day, with photos as markers, a flight arc or a hike with its elevation profile by distance or time.
  Tilt the map for a 2.5D view with the route raised by its height; in slideshows and videos the route draws
  itself with a plane, a walker or your own image moving along it while the camera circles.
- **Templates, not code.** Pages, slides, scenes and elements come from template files you can copy and
  change. Photos can be placed freely, rotated, mirrored, cropped, zoomed or tilted in perspective. Text uses
  any font on your computer or one you add; fonts travel inside the project file.
- **Three outputs first.** A print-ready PDF photo book, a slideshow, and a video with animated maps. More
  formats plug in without changing the core.
- **Work with an assistant.** An AI assistant that supports MCP can read the project and build pages while
  you watch; its changes appear in the open window and can be undone like your own.

Everything is saved in one `.jourfin` file. Nothing leaves your computer unless you turn on an online map
style or connect your own Immich server.

## Install

Each [release](https://github.com/travelrepo-org/jourfin/releases) carries one-line installers that install for
your user only, without administrator rights:

```sh
# Linux and macOS
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash
```

```powershell
# Windows
irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1 | iex
```

Running the command again updates Jourfin. [docs/install.md](docs/install.md) has the options, uninstalling and
the packages; [docs/development.md](docs/development.md) how to build from source.

## Documents

| Document | Content |
| --- | --- |
| [AGENTS.md](AGENTS.md) | Rules for contributors and implementing agents |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Solution structure, boundaries, rendering, geo, MCP, packaging |
| [docs/PROJECT_FORMAT.md](docs/PROJECT_FORMAT.md) | The `.jourfin` file: container, document model, compatibility |
| [docs/GEO.md](docs/GEO.md) | Timeline fusion, gap filling, map styles |
| [docs/TRACKS.md](docs/TRACKS.md) | Recordings, the track editor, elevation profiles, tilted and animated routes |
| [docs/tasks/](docs/tasks/README.md) | Implementation tasks per milestone, for the implementing agent |
| [docs/mockups/](docs/mockups/README.md) | Static UI mockups of every main view |
| [docs/VIDEO_AND_360.md](docs/VIDEO_AND_360.md) | Videos, motion photos and 360° on pages |
| [docs/TEMPLATES.md](docs/TEMPLATES.md) | Template files for pages, slides, scenes, elements and themes |
| [docs/OUTPUTS.md](docs/OUTPUTS.md) | Photo book, slideshow and video, and how to add a format |
| [docs/MEDIA_SOURCES.md](docs/MEDIA_SOURCES.md) | Folders, Immich, GPX, and how to add a source |
| [docs/JOURFIN_UX.md](docs/JOURFIN_UX.md) | Desktop workflow and interface |
| [docs/mcp.md](docs/mcp.md) | The MCP server for AI assistants |
| [docs/jourfold-integration.md](docs/jourfold-integration.md) | How Jourfold finds and starts Jourfin |
| [docs/BRAND.md](docs/BRAND.md) | Logo, colours, type |
| [docs/ROADMAP.md](docs/ROADMAP.md) | Milestones to a first release |
| [docs/RELEASES.md](docs/RELEASES.md) | How releases are made, installed and named |
| [docs/EXAMPLE_DATA.md](docs/EXAMPLE_DATA.md) | The places, people and currencies examples and tests may use |
| [docs/install.md](docs/install.md) | Installing, updating and removing Jourfin |
| [docs/release-smoke.md](docs/release-smoke.md) | What to check by hand before a feature release |
| [docs/OPEN_QUESTIONS.md](docs/OPEN_QUESTIONS.md) | Decisions still to make |
| [docs/development.md](docs/development.md) | Building and testing |

## Development

Requires a .NET 10 SDK (CI uses 10.0.404), Git and Python 3. Place TravelRepo at `../travelrepo` for workspace
builds.

```sh
dotnet build Jourfin.sln
dotnet test Jourfin.sln
dotnet run --project src/Jourfin.Cli -- validate samples/minimal.jourfin --verbose
```

| Command | Purpose |
| --- | --- |
| `jourfin new <file> --name <name> --storage portable\|linked` | Create an empty project |
| `jourfin info <file>` | Show what a project holds |
| `jourfin validate <file>` | Check a project for problems |
| `jourfin export <file>` | Export a photo book as PDF, with its problems listed first |
| `jourfin --mcp <file>` | Let an AI assistant work on the project (MCP); see [docs/mcp.md](docs/mcp.md) |

See [docs/development.md](docs/development.md).
