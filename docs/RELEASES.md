# Releases

Jourfin is released the way Jourfold is, from 0.1.0 on (OPEN_QUESTIONS #38, #39). The scripts and the
workflow are Jourfold's, adapted; where the logic is the same it stays the same, and each script's header
says it is kept in step with Jourfold's.

## 1. One place for release notes

Each version has `docs/releases/<version>.yaml`, the only place its notes are written:

```yaml
# Release notes for Jourfin 0.3.0. "highlights" appear once in the app after the update; all sections go
# into CHANGELOG.md and the GitHub release. English is required; other languages fall back to English.
version: 0.3.0
date: 2027-03-01
highlights:
  - icon: book-open
    en: "A trip from Jourfold and a folder of photos become a PDF photo book."
    de: "Aus einer Reise aus Jourfold und einem Ordner mit Fotos wird ein PDF-Fotobuch."
changes:
  - en: "…"
    de: "…"
fixes:
  - en: "…"
    de: "…"
```

- Every release has at least one highlight, in English and German. The version being released needs every
  language the app ships (`src/Jourfin.UI/Strings/*.json`); older releases may lack a later language and
  then show English.
- `eng/changelog.py` writes `CHANGELOG.md` from these files; `--check` fails when a file is invalid, the
  current version has no complete file, or `CHANGELOG.md` is stale. CI runs it with `--unreleased`, which lets
  the current version lack its file until the release pull request adds it; the release workflow runs it without.
- A pre-release such as `0.2.0-rc.1` uses the notes of its release (`0.2.0.yaml`) unless it has a file of its own.
- The same files are embedded in the app (§4) and become the GitHub release text (§3). Nothing is written
  twice.

## 2. Release pull requests

A fix or feature pull request never changes the version and never adds release notes. A release gets its
own pull request from `release/<version>`, holding the fix or feature branches plus one release commit:
`Version` in `Directory.Build.props`, `docs/releases/<version>.yaml`, `CHANGELOG.md`, and anything else
labelled with the version (README screenshots of changed views), and the release's file samples: a copy of
`samples/*.jourfin` in `samples/compat/<version>/`, which `CompatibilityTests` opens with every later version
(PROJECT_FORMAT §7). Its description says which pull requests to merge first. Anything that can count as a patch stays a patch (0.x.y+1); a new minor version only when
the change clearly is one, and only after asking (AGENTS.md, "Releases").

## 3. Publishing

The maintainer merges the release pull request, then publishes a GitHub release with the tag
`v<Version>`; title and notes may stay empty. `.github/workflows/release.yml` then:

1. makes the release a **pre-release, not latest**, until its files are attached, so the install scripts
   never pick up a release without files;
2. checks that the tag matches `Version` and that the TravelRepo it builds against has `TravelRepoVersion`
   (`eng/version.py --check-tag`), and that the release notes are complete (`eng/changelog.py --check`);
   nothing is built otherwise;
3. writes the release text **below** whatever the release already says: an Install section and the
   highlights, changes and fixes from `docs/releases/<version>.yaml` (`eng/changelog.py --release-body`),
   after a marker line so a later run replaces only its own part;
4. names a release without a title **"Jourfin &lt;version&gt; “&lt;code name&gt;”"** (§6);
5. builds and tests on Ubuntu, Windows and macOS against the TravelRepo tag `v<TravelRepoVersion>`, and
   packages the six runtimes: `jourfin-linux-x64.tar.gz`, `jourfin-linux-arm64.tar.gz`, `.deb` for amd64 and
   arm64, `jourfin-osx-arm64.tar.gz` and `jourfin-osx-x64.tar.gz` (with `Jourfin.app`), and the Windows
   installer for x64 and arm64 (Inno Setup, `eng/windows.iss`), each with the window, the `jourfin`
   command, fonts, templates, map data and, from 0.2, the pinned ffmpeg fallback;
6. attaches the packages, `SHA256SUMS` and the two install scripts, which name the repository that built
   them, so forks install from themselves;
7. makes a tag without a suffix (`v0.3.0`) a full, latest release; a tag with a suffix (`v0.3.0-beta.1`)
   stays a pre-release.

If anything fails, the release goes **back to draft**: fix the problem and publish it again. A manual run
(`workflow_dispatch` with the tag) checks and builds a published release again. Before publishing a
feature release, the maintainer goes through `docs/release-smoke.md` on a fresh system per platform.

## 4. In the app

- **What's new.** The first start after an update shows the new version's highlights once, with their
  icons, in the interface language, and a link to every change. It is skipped on the very first start.
- **Changes.** Help → "What's new in Jourfin" and the About window list every release with its date,
  highlights, changes and fixes, newest first.
- Both read the release files embedded at build time; nothing is fetched.

## 5. Installing

`install.sh` (Linux and macOS) and `install.ps1` (Windows) are attached to every release:

```sh
curl -fsSL https://github.com/travelrepo-org/jourfin/releases/latest/download/install.sh | bash
```

```powershell
irm https://github.com/travelrepo-org/jourfin/releases/latest/download/install.ps1 | iex
```

- They download the package for the system and processor, check it against `SHA256SUMS`, and install for
  the current user only, without administrator rights.
- Linux: `~/.local/share/jourfin-app`, the `jourfin` command in `~/.local/bin` (`jourfin --open <file>`
  starts the window), an application menu entry, the `.jourfin` file type and the `jourfin://` scheme.
  macOS: `~/Applications/Jourfin.app` and `jourfin` in `~/.local/bin`. Windows:
  `%LOCALAPPDATA%\Programs\Jourfin`, a Start menu entry, the file type and the scheme, `jourfin` on the
  user's `PATH`.
- Running the command again updates and says so ("Jourfin was updated from 0.1.0 to 0.2.0."); the old
  version is replaced only after the new one is downloaded, verified and unpacked. Options: `--version
  v0.2.0`, `--no-desktop`, `--uninstall`; environment `JOURFIN_INSTALL_DIR`, `JOURFIN_BIN_DIR`,
  `JOURFIN_DOWNLOAD_BASE` (a mirror). Uninstalling never touches projects or local data unless asked.
- Installing writes the launcher file Jourfold looks for (jourfold-integration.md §1): `Jourfin.Desktop
  --install-desktop` on Linux (with the menu entry, file type and scheme), `--write-launcher` on macOS, with
  `--no-desktop` and from the Windows installer. The app writes it again at every start, and uninstalling removes
  it when it points to the removed copy.
- `docs/install.md` describes it for users, as Jourfold's does. A CI job installs the built packages with
  both scripts from a local mirror (`JOURFIN_DOWNLOAD_BASE`) on all three systems and starts `jourfin
  --version`.

## 6. Code names

Every release has a code name: an alliterative adjective and a sea creature, such as "Adventurous
Anchovy". The rule is Jourfold's:

- The letter and the creature come from `major.minor` (a hash of `jourfin:<major.minor>`), and a feature
  release (x.y.0) and its pre-releases take one of the letter's `adjectives`.
- **A patch release keeps the letter and the creature and changes only the adjective**: 0.3.0 might be
  "Brave Barracuda", 0.3.1 "Bold Barracuda", 0.3.2 "Breezy Barracuda". The patch adjectives come from the
  letter's `adjectives` and the longer `patchAdjectives`, in an order of their own per feature release.
- The words are in `src/Jourfin.Application/CodeNames.json` (the adjectives are Jourfold's), `python3 eng/version.py --codename [version]` prints the
  name, and a test keeps the script and the app in agreement. Released names are frozen: changing
  `adjectives` or the creatures renames released versions.
- The creatures, four per letter (the letters of Jourfold's list): Anchovy, Angelfish, Albacore, Archerfish · Barracuda, Blenny, Bonito, Beluga · Clownfish, Cod, Cuttlefish, Coelacanth · Dolphin, Dory, Damselfish, Dugong · Eel, Eelpout, Escolar, Emperorfish · Flounder, Frogfish, Filefish, Flagfish · Grouper, Goby, Garibaldi, Gurnard · Halibut, Herring, Hogfish, Hake · Icefish, Inkfish, Ide, Ilisha · Jellyfish, Jack, Jawfish, Jobfish · Koi, Kingfish, Krill, Kelpfish · Lionfish, Lanternfish, Lobster, Lamprey · Marlin, Mackerel, Manatee, Minnow · Narwhal, Nautilus, Needlefish, Nase · Orca, Octopus, Oarfish, Otter · Pufferfish, Perch, Porpoise, Pike · Ray, Remora, Roughy, Redfish · Seahorse, Sardine, Swordfish, Starfish · Tuna, Trout, Tarpon, Triggerfish · Unicornfish, Urchin, Uaru, Umbra · Viperfish, Vaquita, Velvetfish, Vendace · Wrasse, Whale, Walrus, Wahoo · Zebrafish, Zander, Zingel, Zope.
- The About window, the release title and `jourfin --version` show the code name.

## 7. Looking for updates

Only copies from GitHub releases look for newer versions: the build property (or environment variable)
`JourfinDistribution` is `github` there. Once a day at start they ask GitHub for the latest release,
sending only the app's name and version, and say on the start screen when there is a newer one: **View
release** opens its page, **Skip this version** stays quiet until the next one, **Stop checking for
updates** turns it off, as does **Check for new versions** under Settings → General, where **Check now**
asks at once. Nothing is downloaded or installed. Copies built from source or for a store never ask.
