# T04 Trips

Branch: `0.2/t04-trips`. Depends on: 0.1. Read: `docs/jourfold-integration.md` (all of it),
`docs/PROJECT_FORMAT.md` §3.4, `docs/GEO.md` §§1, 7, `docs/EXAMPLE_DATA.md`, TravelRepo's public API
(`TravelRepo.Git`, `TravelRepo.Documents`), OPEN_QUESTIONS #21, #30–32.

## Goal

A project links one or more Jourfold trips and reads them through TravelRepo: days, places, journeys, stays,
people and attachments, in a snapshot inside the project. It follows new versions made in Jourfold within
seconds, as one undoable step.

## Scope

1. **Jourfin.Trip.** Open a local TravelRepo trip at a version (commit) and variant; map it to Core: days,
   schedule items with flexible times, places with coordinates and zones, transport legs, stays, people,
   attachments (documents usable as images, and track files for T05).
2. **Snapshots.** `document/trip/<id>.yaml` as PROJECT_FORMAT §3.4; the project opens without the trip
   repository; the trip reference records path, remote, variant and commit.
3. **Link and unlink.** "Link a trip" from the Trips page, the start screen's New project card (Jourfold's
   trips from its local state) and `--from-trip FOLDER`; several trips per project.
4. **Chapters per day.** Suggested chapters per trip day in the trip's zone, titled from the day's places;
   suggestions only, overrides survive (AGENTS.md).
5. **Following versions.** The watcher of jourfold-integration §4a: refs and packed-refs, debounce, one
   undoable "Updated from trip" command naming what changed, overrides kept; "Use them now" for unsaved
   changes; the per-trip setting; the header states.
6. **Trips page.** Linked trips with their dates, zone, version and state; update, unlink, open in Jourfold.
7. **Trip fixtures.** `tests/fixtures/trips/spring-in-japan` (the sample trip from `tests/example-data.yaml`
   as a TravelRepo repository, built by a test helper with TravelRepo's own writer), `hamburg` and
   `new-zealand` (with a date-line crossing to Vancouver), each with a few synthetic attachments.

## Out of scope

Trips from GitHub (0.7), writing into a trip (never in v1), recordings from attachments (T05 consumes
what this task reads).

## Acceptance

- Linking the sample trip gives 8 days, its places, the two flights and the trains, and chapters per day.
- A commit made to the fixture trip while the project is open appears within two seconds as one undoable
  step; an overridden chapter title stays.
- The project opens and shows the trip after the trip folder was deleted.
- Works without TravelRepo checked out beside Jourfin (TravelRepo from NuGet).

## Assumptions while questions wait

Jourfold's trips are found through Jourfold's local state as `JourfoldLocator` already reads it; nothing is
added to Jourfold in this task.
