# Decisions and open questions

Answers recorded on 2026-11-15 after the first review, #33 to #37 on 2026-11-18, #38 and #39 on 2026-11-19. Each decision is reflected in the documents named;
the few items still open are at the end.

## Decided

| # | Topic | Decision | Where |
| --- | --- | --- | --- |
| 1 | Container | One `.jourfin` ZIP file with stored media and atomic save. A bundle folder is not planned. | PROJECT_FORMAT §1, ADR-001 |
| 2 | Storage mode | Asked when a project is created, portable or linked, both explained; no silent default; changeable later. | PROJECT_FORMAT §1, JOURFIN_UX §1 |
| 3 | Slideshow | Offline HTML plus in-app presentation mode, plus a landscape screen PDF (one slide per page, no bleed options). PPTX later. | OUTPUTS §3 |
| 4 | ffmpeg | Compatible system ffmpeg preferred, pinned build bundled as fallback on every platform. | OUTPUTS §4, ARCHITECTURE §2 |
| 5 | Map data | Natural Earth bundled for offline styles (with populated places for the gazetteer). Raster tiles opt-in in 0.6; vector tiles (OpenFreeMap/Protomaps) and relief from elevation data in 1.x. | GEO §8–9, ROADMAP |
| 6 | Online providers | Opt-in, configured like Jourfold's `config/map-providers.json`, attribution baked in; only providers whose terms allow app and print use are preconfigured (OpenFreeMap, keyed Stadia/Thunderforest); not the OSM standard tile server. | GEO §8 |
| 7 | License | GPL-3.0-or-later for the whole repository. | LICENSE, Directory.Build.props |
| 8 | Names | `Jourfin.*`, `travelrepo-org/jourfin`, app data folder `jourfin`, `.jourfin`, `jourfin://`. Web page under the Jourfold site (jourfold.dev) once it exists; until then only the repository is linked. | Directory.Build.props |
| 9 | Jourfold integration | Launch only in v1. PDF back to the trip and a route extension are 1.x. | jourfold-integration |
| 10 | System fonts | Never bundled. Only user-added font files and template fonts travel with the project; system fonts get a diagnostic and "Add a font file". | PROJECT_FORMAT §4 |
| 11 | Print | sRGB PDF with bleed and crop marks in v1; CMYK/ICC and PDF/X later. Generic sizes and home printing ship; print-service measurements are user-made preset files, editable in Jourfin, shared across projects. | OUTPUTS §2, TEMPLATES §6 |
| 12 | Video | H.264 MP4 1080p default, 4K option, H.265 and VP9/WebM options, user audio files with fades and normalization, no bundled music. | OUTPUTS §4 |
| 13 | Sources after Folder and Immich | Nextcloud/WebDAV, then Apple Photos (macOS), then phone over USB. Google Photos not planned. | MEDIA_SOURCES §7 |
| 14 | People and ML | No recognition in v1; tags only. `IPeopleProvider` seam for Immich, Apple Photos and a possible local recogniser later. | ARCHITECTURE §5, MEDIA_SOURCES §5a, ROADMAP |
| 15 | Chapters without a trip | Time and distance clustering with titles from the bundled offline gazetteer; online geocoder opt-in later. | GEO §7 |
| 16 | Suggestions | Everything derived is a suggestion with provenance, overridable by user and assistant; overrides survive rebuilds. | AGENTS.md |
| 17 | Mobile and collaboration | Both on the roadmap after 1.0; v1 keeps them possible by its architecture rules. | ARCHITECTURE §21, ROADMAP |
| 18 | First commit | Pushed to `main` on 2026-11-18 after the review; work continues task by task as in `docs/tasks/`. | – |
| 19 | Library | One library per project; productions reference it; removal from a page keeps the item; removal from the library only when unreferenced. Import browser over the source catalogue with filters; nothing enters by browsing. | PROJECT_FORMAT §1, JOURFIN_UX §3 |
| 20 | Calendar | Fourth kind in v1: month and week layouts, localized names, week start, marks; rendered by the PDF path. Holidays, moon and sun are unscheduled ideas. | OUTPUTS §4a |
| 21 | Several trips | A project links any number of trips (`trips[]`); derived data carries the trip id. | PROJECT_FORMAT §3.1 |
| 22 | Words | Interface says photo book, slideshow, video, calendar, together "Outputs"; file = project; "production" only in code and format. | ARCHITECTURE §6 |
| 23 | Added files | Implicit source for drag and drop, paste and file dialogs; embedded even in linked projects unless chosen otherwise. | PROJECT_FORMAT §1 |
| 24 | Shell | The desktop shell mirrors Jourfold's: sidebar 236 with lockup and version, project switcher, Ctrl K; two-line header with the bell; inspector 384; About and Settings in Jourfold's layout; start screen as a project library. Boards in `docs/mockups/`. | JOURFIN_UX §2, docs/mockups |
| 25 | Stage navigation | Sidebar section headers Collect / Arrange / Produce are the stage indicator; more headers may be added; no stage header in the workspace. | JOURFIN_UX §2.1 |
| 26 | Media tray | At the bottom of the editor, above the filmstrip; to be confirmed in real use. | JOURFIN_UX §2.5 |
| 27 | Free order | Nothing requires a trip, a time or a place. The Timeline page is always present but may be empty; chapters are named groups in the user's order; a book from an unordered pile is a supported use. | JOURFIN_UX §1.1, GEO §7 |
| 28 | Mark | Candidate 08, the page with Jourfold's landscape, is the Jourfin mark (`assets/branding/mark.svg`). | BRAND.md |
| 29 | Kind marks | The app mark never changes with the current output; each output kind ships its own coloured mark (book = candidate 02, video = 03, slideshow = 06, calendar new) shown in the sidebar's output list and wherever the kind is named. | BRAND.md, OUTPUTS §6 |
| 30 | Trips from GitHub | Jourfin links trips from GitHub through TravelRepo's `GitHubProvider` and Git libraries: sign in, list the App's installations and TravelRepo repositories, clone read-only into Jourfin's cache, record remote URL and commit in the project. Planned for 0.7. | jourfold-integration §5, ROADMAP 0.7 |
| 31 | GitHub sign-in shared with Jourfold | Same GitHub App as Jourfold (client id at build time), so repositories granted once are visible in both; Jourfin signs in itself by device flow. "Use Jourfold's sign-in" copies Jourfold's token from the OS secret store only on an explicit click, with the macOS keychain prompt as is, and never the other way round. | jourfold-integration §5 |
| 32 | Follow trip versions | Jourfin reads the latest version (commit) of a linked trip, never the working tree by default, and applies each new version made in Jourfold within seconds as one undoable "Updated from trip" command, overrides kept. Unsaved Jourfold changes are shown as a notice with "Use them now". Per trip: Versions (default) / Every change / Off; GitHub trips follow by opt-in fetch. | jourfold-integration §4a, ROADMAP 0.2 |
| 33 | Videos on pages | A video can go in any photo slot: a chosen still in books, calendars and slideshow PDFs; a clip (start, end, volume, speed) in slideshows and videos. ffmpeg decoding moves to 0.2. | VIDEO_AND_360 §2, §4 |
| 34 | Motion photos | Samsung/Google motion photos and iPhone Live Photos are one library item: the photo plus its clip; books show the photo or another frame, slideshows and videos the photo or, on request, the clip. | VIDEO_AND_360 §1 |
| 35 | 360° on static pages | Three views per element: flat view (yaw, pitch, roll, field of view), panorama strip, little planet. | VIDEO_AND_360 §3 |
| 36 | 360° in time | A moving flat view by keyframes in slideshows and videos. An interactive 360° viewer in the HTML slideshow and 360° video export are ideas, not planned. | VIDEO_AND_360 §3, ROADMAP |
| 37 | 360° raw files | Only finished (stitched) equirectangular exports; raw dual-fisheye files (DJI Osmo 360 `.OSV`, Insta360, GoPro Max) get a hint to export them first. Checked first with a DJI Osmo 360. | VIDEO_AND_360 §1, §5 |
| 38 | Releases | As Jourfold's, from 0.1.0 on: release pull requests; notes only in `docs/releases/<version>.yaml`, from which `CHANGELOG.md`, the GitHub release text and the app's What's new and change list come; publishing the tag makes a pre-release until files are attached, back to draft on failure; packages for six runtimes, install scripts for Linux, macOS and Windows; update check for GitHub copies. Task T07. | RELEASES.md, tasks/0.1/T07 |
| 39 | Code names | Alliterative adjective and sea creature (fins, to suit the name), Jourfold's rule with Jourfin's own words; a patch release changes only the adjective, never the letter or the creature. | RELEASES.md §6 |

| 40 | Recordings and tracks | Imported recordings never change; a track is a recipe of recording ranges, cuts, moved points, drawn parts, photo paths and legs, with joins and filters. Fully made-up tracks (a flight) are ordinary tracks. | TRACKS.md §1–3 |
| 41 | Track editor in 0.2 | The editor comes with the import in 0.2; the views follow their outputs: route on maps, tilted view and elevation profile in 0.3, animation in 0.4 (slideshow) and 0.5 (video). | TRACKS.md §11, ROADMAP |
| 42 | Map background | An online background for the editors comes forward from 0.6 to 0.2, opt-in; offline styles remain the default. Which provider: #48. | TRACKS.md §7, GEO.md §8 |
| 43 | Track formats | GPX, FIT, TCX, KML/KMZ, GeoJSON, the Dawarich export, OwnTracks JSON and Google location history (older Takeout and the newer export from the phone) from 0.2; Google history is cut to the chosen range before anything is stored. | TRACKS.md §2 |
| 44 | Tilted view | 2.5D first as a tilted map plane with the track lifted by its elevation and a curtain, offline, with a fixed camera in static outputs and orbit, fly-along and reveal in time; real terrain from an elevation model later (1.x). | TRACKS.md §5.3 |
| 45 | One container | Elevation belongs to the track; the route on a map, the elevation profile (own element, x by time or distance, pauses kept or trimmed) and the tilted view are views of the same track. | TRACKS.md §5 |

| 46 | Trip attachments | GPX, FIT, TCX, KML and GeoJSON files attached to a linked trip's schedule items are read as recordings on link and every update, and each item gets one track as a suggestion from the trip (name, kind and day from the item); edits survive updates, a deleted track stays deleted. | TRACKS.md §2.4 |
| 47 | Duplicate recordings | The same file is one recording with several origins. Recordings of the same way (≥ 80 % overlap in time, ≤ 30 m median distance) are recognised and one is suggested, the more precise; the other stays as a reference. Google location history always gives way to a real recording. | TRACKS.md §2.5 |
| 48 | Online map providers | Outputs use only OpenFreeMap's vector tiles, drawn by Jourfin (from 0.3), behind an `IMapTileProvider` interface so more providers can follow. Editors use OpenStreetMap's raster tiles exactly as Jourfold does (from 0.2), with a configurable server so both apps can move to an alternative together; editor tiles never reach an output. | GEO.md §8, TRACKS.md §7 |
| 49 | Order towards the first real book | The first real use is a photo book of a trip whose photos are on an Immich server, with Sam's photos as files, Sam's Dawarich export, sporadic GPX tracks and stitched 360° photos, made by hand or by an assistant. So 0.3 also takes the Immich source (from 0.6) and a first MCP server (from 0.4); the time tools follow with slideshows in 0.4. Stickers are an idea, not scheduled. | ROADMAP, MEDIA_SOURCES §3, mcp.md |
| 50 | Immich access | Read-only: a key with reading rights for assets, thumbnails, originals and albums is enough and recommended; one with all rights works. Filters by album, time and place, combinable, defaulting to the trip's dates and places; the place radius is computed locally. | MEDIA_SOURCES §3 |

## Still open

New questions go here with the assumption the documents currently make, so work can continue while they wait.

| # | Question | Assumption meanwhile | Where |
| --- | --- | --- | --- |
| 51 | Fonts bundled for books | Plus Jakarta Sans and Outfit (already bundled), plus Source Serif 4 for a serif and Caveat for handwriting, all under the SIL Open Font License; more only on request. | docs/tasks/0.3/T01, PROJECT_FORMAT §4 |
