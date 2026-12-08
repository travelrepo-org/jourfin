# Jourfold ↔ Jourfin

Jourfold plans the trip; Jourfin tells its story afterwards. The two are separate applications with
separate installs. This document is the contract between them; the Jourfold side is implemented in the
Jourfold repository, on a branch with the same name as the Jourfin change.

## 1. Discovery: how Jourfold knows Jourfin is installed

Jourfin writes a launcher file on every start and on install:

```text
Linux:    $XDG_DATA_HOME/jourfin/launcher.json      (default ~/.local/share/jourfin/launcher.json)
macOS:    ~/Library/Application Support/Jourfin/launcher.json
Windows:  %LOCALAPPDATA%\Jourfin\launcher.json
```

```json
{
  "version": "0.1.0",
  "executable": "/home/alex/.local/share/jourfin-app/Jourfin.Desktop",
  "protocol": 1,
  "capabilities": ["from-trip", "open-project"]
}
```

Jourfold reads it when it builds a trip's menu; if the executable exists, the entry is shown. No registry
scanning, no PATH guessing; the file is the single mechanism on all three platforms. Jourfin removes it on
uninstall where the installer can (Windows, Debian); a stale file whose executable is missing counts as not
installed.

In addition Jourfin registers the `.jourfin` file association and the `jourfin://` URL scheme for ordinary
desktop use. Jourfold does not depend on the scheme.

## 2. Start: how Jourfold hands over a trip

```sh
Jourfin.Desktop --from-trip "/path/to/trip" [--variant <branch>] [--title "<title>"]
```

- Jourfin opens a new, unsaved project with the trip linked and the snapshot imported, in the Collect
  stage, asking for photos. If a `.jourfin` project already references this trip (by remote URL or path)
  in Jourfin's recent list, Jourfin offers to open that instead.
- `--variant` names the Git branch to read; without it, the currently checked-out branch.
- The trip is read with the TravelRepo libraries at the latest version (commit) of the variant, not at
  the working tree; the snapshot records that commit for later "Update from trip" and "what changed"
  information. Unsaved changes in Jourfold are shown as a notice and imported only on request (§4a).
- Jourfin never writes into the trip folder, including `.travelrepo/`.

Protocol version 1 is this argument set. Jourfold passes only what the launcher file's `protocol` allows.

As built in 0.3 (T12): Jourfold's `ExternalTools` reads the launcher file (a missing program, a protocol below 1
or no `from-trip` count as not installed) and starts Jourfin with an argument array; the entry sits in both trip
menus and the search, and without Jourfin explains it and offers the releases page. Jourfin reads `--title` as the
new project's name and `--variant` as the variant Jourfold is on, which is the one checked out and so the one
Jourfin reads. The recent list remembers the trip folders each project links, so a project that already links
the trip is offered first ("Open “…”") and a new one second.

## 3. Jourfold side

- `IExternalTools` service in `Jourfold.Infrastructure` with `FindJourfin()` reading the launcher file
  and `StartJourfin(tripPath, variant)` starting the process with argument arrays.
- Trip menu entry and command palette command: **Create a photo book, slideshow or video with Jourfin…**
  for every trip (the planner cannot know the trip is over; a trip whose end date has passed may show the
  entry more prominently, for example in the library card's menu). When Jourfin is not installed, the
  entry leads to a short sheet that explains Jourfin and links to its releases page; nothing is downloaded
  automatically.
- Strings in en and de; a test with a fake launcher file in a temporary data home; README sentence and
  user-guide paragraph.
- Nothing from Jourfin is referenced at build time.

## 4. Jourfin side

- `--from-trip` in `Jourfin.Desktop/Program.cs`, routed to `Jourfin.Application`.
- "Open in Jourfold" in Jourfin's Trip page uses the same idea in reverse: Jourfold writes
  `jourfold/launcher.json` from version X on (a Jourfold change), or Jourfin falls back to the `jourfold://`
  scheme that Jourfold already registers. Until then the button is hidden when Jourfold is not found.
  With several trips in a project the button is a menu; the trip the current selection belongs to comes
  first. Jourfold opens one trip per window, so each choice opens its own window.

## 4a. Live updates: Jourfin follows versions made in Jourfold

The round trip must feel immediate: a place looks wrong in Jourfin, the user opens the trip in Jourfold,
moves the pin, creates a version, and the map in Jourfin follows within seconds, without a click in
Jourfin. Jourfold saves continuously into the working tree and makes a Git commit only on "Create
version"; Jourfin follows the versions, because a version is the moment the user says "this is right",
and because the book stays reproducible ("built from version X").

- **What Jourfin reads.** By default the latest version (commit) of the linked variant, through
  `TravelRepo.Git`, never the working tree. The snapshot records the commit. A trip without any version
  yet falls back to the working tree with the notice below.
- **Watcher.** While the project is open, Jourfin watches `.git/HEAD`, `.git/refs/heads/<variant>` and
  `packed-refs` of each linked local trip (polling fallback for network drives, 500 ms debounce). A new
  commit is applied as one undoable command, labelled "Updated from trip" with what changed ("1 place
  moved, 2 titles"), through the same path as the manual "Update from trip". Derived values follow
  (positions inferred from that place, chapter titles still marked as suggested, map regions on auto);
  everything the user or an assistant overrode stays, as always.
- **Unsaved changes in Jourfold.** Jourfin also watches the trip's files, but only to know that Jourfold
  has changes not in a version yet. It shows that at the trip chip ("Jourfold has changes not in a version
  yet · Use them now") and on the Trips page; it does not apply them. "Use them now" imports the working
  tree once, and the snapshot says "version X plus unsaved changes" until the next version arrives.
- **Recordings attached in Jourfold.** Track files attached to schedule items (GPX, FIT, TCX, KML, GeoJSON) come
  with every update as recordings, and each item gets a suggested track (TRACKS.md §2.4). Attaching a GPX to the
  hike in Jourfold during the trip is therefore enough for the route to appear in Jourfin.
- **Per-trip setting** `follow`: `versions` (default), `changes` (every save in Jourfold, applied at once,
  for people who never create versions), `off` (manual "Update from trip" only). The header shows "Trip up
  to date", "Trip changed · updated just now", or "Trip changed · Update" when following is off.
- Nothing is written into the trip, and nothing new is sent: for a GitHub-backed trip (0.7) following is a
  periodic fetch that the user turns on per trip, since it talks to the network; it then behaves exactly
  like `versions`.
- No change in Jourfold is needed; the watcher reads what Jourfold already writes. Later Jourfold's
  "Create version" dialog may mention that Jourfin will pick the version up.

## 5. Trips from GitHub and the shared sign-in (0.7)

Jourfold keeps trips on GitHub through TravelRepo's `GitHubProvider` (GitHub App, device flow, no
client secret in the app) and `TravelRepo.Git`. Jourfin reuses both libraries unchanged; nothing is
re-implemented.

- **Same App.** Jourfin's release build receives the same GitHub App client id as Jourfold's
  (`JourfinGitHubClientId` from the organisation's repository variable, stored as assembly metadata
  exactly as Jourfold does). The App's installation is per user and repository, so a repository a user
  granted to the App for Jourfold is visible to Jourfin after Jourfin signs in. Builds without the id
  ask for one, as Jourfold's do.
- **Own sign-in first.** "Link a trip → From GitHub" signs in with the device flow (a code and a browser
  page, half a minute), stores the token in Jourfin's own entry of the OS secret store (application
  "Jourfin"), lists installations and TravelRepo repositories with TravelRepo's discovery, and clones
  the chosen one read-only into Jourfin's cache (`<data>/trips/<hash>/`). The project records the remote
  URL, the variant and the commit; "Update from trip" fetches. Jourfin never pushes, never writes into
  the clone, and never stores a token in the project file.
- **"Use Jourfold's sign-in".** Offered when Jourfold's launcher file exists and its secret store entry
  is readable: Jourfin copies the token into its own entry once, on an explicit click, and says so in
  one sentence ("Jourfin now uses the GitHub account you connected in Jourfold. Disconnecting in one
  app does not disconnect the other."). Linux Secret Service and Windows Credential Manager allow the
  read; the macOS keychain asks the user with its own dialog, which is the right moment to say what is
  happening. Jourfold never reads Jourfin's entry. Tokens of the App do not expire (TravelRepo's
  provider has no refresh step); if the App is ever switched to expiring tokens, the copy becomes a
  single shared entry owned by TravelRepo (application "TravelRepo") with a refresh lock, and both
  apps move to it in the same release.
- **Search.** The GitHub tab of "Link a trip" has Jourfold's search over the installations' repositories,
  with the same progress bar and the same "not installed for any repository" explanation that opens
  the App's installation page. Shared trips appear in Jourfin's start screen under "From a trip" with a
  cloud icon, as in Jourfold's library.
- **Privacy.** Nothing is fetched before the user picks a repository; Settings → GitHub shows the account,
  the App, the cache size and "Disconnect" (which also offers to delete the cached clones).

## 6. Later (not v1)

- Jourfold accepts `jourfold://open?trip=<path or remote>&date=<yyyy-mm-dd>` so "Open in Jourfold" from a
  day's chapter lands on that day in the timetable (a Jourfold change; protocol note in the launcher file).

- Jourfin attaches the finished PDF to the trip as a TravelRepo document, through TravelRepo commands, as
  an explicit user action.
- TravelRepo gains an optional extension for tracks and photo positions so a Jourfold user can see the
  recorded route; Jourfin would then write through TravelRepo, never directly.
- Jourfold shows "Photo book exists" with a link to the project file.
