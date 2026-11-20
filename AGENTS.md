# Jourfin repository instructions

These rules apply to the Jourfin repository in addition to the workspace-level instructions. Read
`docs/ARCHITECTURE.md` before changing structure, `docs/PROJECT_FORMAT.md` before touching anything that is
saved, and `docs/OPEN_QUESTIONS.md` for decisions that are still open.

## What Jourfin is

Jourfin turns a finished trip into something to keep: a photo book, a slideshow, a video or a photo
calendar. It reads a
TravelRepo trip (places, schedule, stays, people, documents) and adds what a trip repository does not hold:
photos and videos from folders or Immich, GPX tracks, and free text. From these it builds one trip timeline
with positions, suggests photos and chapters, renders maps in several styles, and lays everything out with
templates. Jourfold is its sibling client; Jourfin is the second TravelRepo client.

Jourfin is TravelRepo first, but a trip is optional: a generic photo book from a folder of photos must work
without any trip. A Jourfin project is one file, not a Git repository.

Time and place are optional too. A pile of photos with no dates, no GPS and no trip must become a book,
a slideshow, a video or a calendar with nothing more than the order the user gives it. The Timeline page
is always there, but nothing requires it: a feature that needs time or place stays quiet when they are
missing, and the manual path works without them. Jourfin is built for trips; it must not insist on one.

## Suggestions, never verdicts

Everything Jourfin derives is a proposal: chapters and their titles, chosen photos, positions, clock
offsets, map regions, captions, layouts. Each carries its provenance and can be overridden by the user
and by an assistant through MCP, and an override survives every rebuild, re-import and "Update from
trip". No derived value is ever final or read-only. When a rule would make something unchangeable, the
rule is wrong.

Photo selection in particular is never final. People take many times more photos than a book holds. A
project has one media library; placing a photo on a page references it, removing it from a page keeps
it in the library, and a photo leaves the library only when no production references it. The library is
the pool to come back to, for the next production or the next draft.

## Boundaries

- Jourfin reads TravelRepo trips through the public TravelRepo libraries. It never writes into a trip
  repository in v1. Canonical trip semantics (time, places, schedule, exports) stay in TravelRepo; do not
  re-implement them. If a rule is about trip data, it probably belongs in TravelRepo.
- `Jourfin.Core`, `Jourfin.Geo`, `Jourfin.Media*`, `Jourfin.Rendering`, `Jourfin.Outputs.*`, `Jourfin.Templates`
  and `Jourfin.Mcp` must not depend on Avalonia, on `Jourfin.Desktop` or on desktop-only APIs. They are the
  reusable product; the desktop app is one client of them, the CLI and the MCP server are the others.
- Jourfin may reuse Jourfold's design tokens, fonts and brand conventions (`docs/BRAND.md`) but does not
  reference Jourfold projects. The two apps talk through the contract in `docs/jourfold-integration.md`.
- Rendering has one implementation (`Jourfin.Rendering`, SkiaSharp). The editor canvas, the PDF, the video
  frames and the slideshow images come from the same scene renderer. Do not add a second layout engine.

## Project file

- `.jourfin` is a single file (ZIP container, YAML manifest, content-addressed assets). See
  `docs/PROJECT_FORMAT.md`. The format is a product surface: every change needs a schema update, a round-trip
  test, a migration or an explicit "older versions cannot open this" note, and a fixture.
- Never silently drop unknown fields or extension namespaces. Preserve what you do not understand.
- Required information never lives only in YAML comments.
- Saves are atomic. A failed save leaves the previous file intact. Media bytes are stored uncompressed and are
  copied between archive versions without re-encoding.
- The project is canonical. Caches, thumbnails, indexes and settings live in the local app data and are
  rebuildable. Deleting local app state must not lose project content.

## Geo and time

- Use Noda Time. Camera timestamps are local wall-clock times of unknown reliability; GPX times are UTC;
  TravelRepo times are zoned. Every fusion step says which it is working with.
- Every position has a provenance (`measured`, `interpolated`, `inferred`, `manual`) and keeps it through
  rendering. Never present an inferred position as measured.
- Imported recordings never change. A track is a recipe (parts, joins, filters) built from them
  (docs/TRACKS.md); edits change the recipe and address points by time or distance, never by index.
- Tests cover DST transitions, a camera clock on the wrong zone, a trip across the date line, photos without
  any location data, and a trip without any track.
- Without a trip, chapters come from time and distance clustering and titles from the bundled offline
  gazetteer; both are suggestions (see above).
- Without times or positions nothing breaks: media stays usable, chapters are named groups in the user's
  order, and anything that needs time or place says so in one line and steps aside. No errors, no
  placeholder dates, no invented positions.

## Templates and outputs

- Page, slide, scene, element and theme templates are declarative files (`docs/TEMPLATES.md`), including the
  built-in ones. A template that needs code is a sign the template language is missing something; extend the
  language, do not special-case the template.
- Outputs implement `IOutputFormat` and declare their capabilities (time, audio, print, interactivity).
  Adding a fourth output must not change `Jourfin.Core`.
- Output rendering is deterministic for a given project, template set and renderer version. Tests compare
  against committed reference renders with a tolerance, on Linux, Windows and macOS.

## Desktop app

- Avalonia and CommunityToolkit.Mvvm, as in Jourfold. Views stay thin; view models orchestrate commands and
  presentation state and are not a second document model.
- All document changes go through commands so they are undoable, observable by the MCP server and testable
  without a window.
- The shell mirrors Jourfold's so the two feel like sisters: sidebar with lockup and version, project
  switcher and Ctrl+K search; two-line header with the bell; inspector on the right; About and Settings
  dialogs in Jourfold's layout; a start screen like Jourfold's trip library. See `docs/JOURFIN_UX.md` §2.
- Follow `docs/BRAND.md` and `docs/JOURFIN_UX.md`. Same tokens, radii, type and dark navy as Jourfold.
  Compact, calm, travel-oriented. No gradients, glass, oversized mobile controls or heavy shadows.
- No user-facing string is hard-coded in XAML or code. English is the source language; German ships complete.
- Keyboard access and screen-reader semantics are release requirements. Direct-manipulation canvas
  operations (move, resize, rotate, crop) also have keyboard and inspector equivalents. State is never
  communicated by color alone.
- Windows, macOS and Linux (GNOME and KDE) are first-class. Platform behavior stays behind services.

## Keeping the future open

- Mobile companion and collaboration are roadmap items, not v1. Do not block them: libraries stay free of
  Avalonia and desktop APIs; commands are serializable and carry entity ids, never indexes or filenames;
  entities keep UUIDs and live in per-entity or per-production files so a future merge can work on them;
  no global mutable singletons; nothing in the format assumes one writer except the lock.
- People on photos: v1 has tags only. `IPeopleProvider` in Core is the seam for Immich people, Apple
  Photos people and a possible local recognition later; nothing else may hard-code the absence.

## MCP and agents

- The MCP server exposes the same commands the UI uses, with the same validation. It has no AI logic.
- When the project is open in Jourfin, the server runs inside the running app so changes appear at once and
  are undoable there; a headless fallback serves a closed file. See `docs/mcp.md`.
- Keep `skills/jourfin/SKILL.md` (the agent guide) in step with the tools and the format.

## Privacy

- Nothing leaves the computer without an explicit user action: no analytics, no crash upload, no automatic
  map tile or Immich access. Online map styles, routing and media servers are opt-in and say what is sent.
- System fonts are never bundled into a project file. Only fonts the user adds as files travel with the
  project; a text in a system font gets a diagnostic naming the substitution on other computers.
- Exports can strip location metadata. Photo books and videos are shared; coordinates of someone's home are
  not. Offer this where locations are rendered.
- Immich API keys and similar secrets go through the OS secret store, never into the project file or logs.
  Jourfin may copy Jourfold's GitHub token into its own store entry only on an explicit click; it never
  reads another app's secrets silently.

## Example data

Agents: read this file again before each task; it changes.

No real travel data ever appears in tests, fixtures, samples, examples, screenshots, comments, code, documentation, pull requests, reviews, commit messages or release notes. That covers real trips, people, places someone went to, bookings, amounts, card charges and dates.

Examples use only these places: the cities below and the places in and around them, such as their stations, airports, hotels, sights and day trips close by.

| Country | Cities | Time zone |
| --- | --- | --- |
| Germany | Hamburg, Berlin, Frankfurt | Europe/Berlin |
| France | Paris, Lyon, Nice | Europe/Paris |
| Japan | Tokyo, Kyoto, Osaka, Nikko, Nara | Asia/Tokyo |
| New Zealand | Auckland, Christchurch, Queenstown, Picton, Wellington | Pacific/Auckland |
| Canada | Montreal, Toronto, Ottawa | America/Toronto |
| Canada | Vancouver | America/Vancouver |
| Canada | St. John's | America/St_Johns |

Together they cover the cases that need a place: daylight saving time in Germany, France and Canada, the opposite season in New Zealand and none in Japan, with their ambiguous and invalid local times; the date line between New Zealand or Japan and Canada; several time zones in one country (Canada); an offset of half an hour (St. John's, UTC−3:30); and journeys by plane, train, car and ferry (Picton–Wellington for ferries). UTC, or an offset zone such as `Etc/GMT+3`, is fine where no place is meant, and so is a point that is not a destination, such as one near the pole for the midnight sun.

Currencies are EUR, JPY (no minor unit), NZD, CAD and USD (for example a booking paid online in dollars). KWD is used only where three decimals are needed, such as rounding tests. A test that needs more currencies than these, such as one that fills a list of recent currencies, uses ISO codes that belong to no country: XTS (reserved for testing), XXX, XAU and XAG.

People are made up: the sample trip's Alex and Sam, or other first names that belong to nobody in particular. Never a real person, account or e-mail address; e-mail addresses and web addresses use the reserved example domains (`example.com`, `example.org`, `.example`, `.invalid`). GitHub accounts in tests and examples are handles that do not exist on GitHub, such as `alex-travels` and `sam-travels`; plain first names such as `alex` are real accounts.

- The default example is Jourfold's sample trip "Spring in Japan" (`src/Jourfold.Application/SampleTrip.cs` in Jourfold, transcribed with its places and coordinates in `tests/example-data.yaml`): Alex and Sam fly from Frankfurt to Tokyo and travel on to Nikko, Kyoto, Nara and Osaka, paying in EUR and JPY. An edge case it does not cover is set on that trip where it fits, otherwise in the places above.
- The list above is also in `tests/example-data.yaml` (docs/EXAMPLE_DATA.md), so Jourfin follows it without Jourfold or TravelRepo; `ExampleDataTests` checks coordinates, time zones, currencies, e-mail addresses and GitHub accounts in the repository against it.
- When someone describes a problem or a feature with an example from a real trip, an agent translates it into the matching case in the places above before writing anything down. It keeps what matters about the example, such as an odd amount, a rounding case or a time zone change, and replaces the names, places, amounts and dates.
- This applies to existing tests, fixtures and documentation too: anything outside these places, currencies and people is moved into them when it is touched.

## Testing

- xUnit v3 and Avalonia headless tests, as in Jourfold. Tests write only to temporary directories and need no
  network, no Immich, no ffmpeg of their own beyond the one the build provides.
- Fixtures: a minimal project, a project without a trip, the Jourfold sample trips with synthetic photos and
  tracks (Tokyo, Hamburg, New Zealand), a camera-clock-offset case, a date-line case, unknown extensions, each
  built-in template, and one reference render per output.
- Property-based tests for container round trips, timeline interpolation and template parameter validation.
- The format's conformance suite (`tests/Jourfin.Tests/Conformance`, docs/PROJECT_FORMAT.md §8) runs every fixture in
  `tests/fixtures/`; a format change adds or updates a fixture and keeps the suite green.

## Documentation and README

- Keep `docs/` consistent with the code: format, templates, outputs, MCP tools, Jourfold contract.
- README stays concise and factual. Frontend changes refresh the affected screenshots with the capture tool
  once it exists; no mockups in place of real captures.
- Release notes are written only in `docs/releases/<version>.yaml` (docs/RELEASES.md).

## Releases

Jourfin is released as Jourfold is (docs/RELEASES.md). A fix or feature pull request never changes the
version and never adds release notes. The version, `docs/releases/<version>.yaml`, `CHANGELOG.md` and
anything else labelled with the version go into a dedicated release pull request from `release/<version>`,
which contains the fix or feature branches plus one release commit. Its description says which pull
requests to merge first.

- Anything that can count as a patch stays a patch (0.x.y+1); a new minor version only when the change
  clearly is one, and only after asking.
- Every release has at least one highlight in its notes, in English and German.
- A patch release keeps its feature release's code name letter and sea creature; only the adjective
  changes.

## Working style for the implementing agent

Follow `docs/ARCHITECTURE.md` and `docs/ROADMAP.md`; the work is cut into tasks under `docs/tasks/<milestone>/`,
one branch and one pull request per task, in the order the milestone's README gives. Decide small things yourself and write significant
deviations down in `docs/adr/`. Collect genuinely blocking questions and ask them together at a checkpoint.
Prefer a working vertical slice (import photos and a trip, build a timeline, lay out one chapter, export one
PDF) over broad scaffolding. No silent mocks or TODOs in place of hard requirements. Changes that need
Jourfold (the "Open in Jourfin" entry) are made in the Jourfold repository with the same branch name, as
described in `docs/jourfold-integration.md`.
