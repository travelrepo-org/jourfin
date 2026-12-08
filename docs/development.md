# Building Jourfin

Install a .NET 10 SDK, Git and Python 3. `global.json` accepts any .NET 10 SDK from 10.0.100 on; CI and
releases use exactly 10.0.404 from `eng/sdk.json`.

Jourfin builds on its own: a clone of this repository is enough. TravelRepo then comes from nuget.org in the
version `TravelRepoVersion` in `Directory.Build.props`, and the projects that use it restore against their
second lock file, `packages.nuget.lock.json`. To change TravelRepo and Jourfin together, check out TravelRepo
into `../travelrepo`: Jourfin then references its projects and uses the usual `packages.lock.json`. Jourfold is
never needed; tests that compare with Jourfold (the shared brand tokens) skip when it is not beside Jourfin.

After changing a package or `TravelRepoVersion`, regenerate both kinds of lock file: `dotnet restore
--force-evaluate` with TravelRepo beside Jourfin, and in a clone without it `dotnet restore --force-evaluate
-p:JourfinNuGetLocks=true`, keeping only the `packages.nuget.lock.json` files that differ from their
`packages.lock.json`.

```sh
dotnet restore --locked-mode
dotnet build Jourfin.sln -c Release --no-restore
dotnet test Jourfin.sln -c Release --no-build
dotnet run --project src/Jourfin.Desktop
dotnet format Jourfin.sln --verify-no-changes --no-restore
```

The solution currently contains project skeletons without product code. `dotnet build` succeeds and
produces empty assemblies; the roadmap's 0.1 milestone fills them.

## Command line

`jourfin` (project `src/Jourfin.Cli`) is a client of the same use cases as the window
(`Jourfin.Application.Projects`). Run it from a build with `dotnet run --project src/Jourfin.Cli -- <args>`.

| Command | What it does |
| --- | --- |
| `jourfin new <file> --name <name> --storage portable\|linked` | Creates an empty project; the storage mode has no default. Never overwrites. |
| `jourfin info <file> [--json]` | Manifest and counts, without loading media |
| `jourfin validate <file> [--json]` | Container, schemas and references; silent when all is well (`--verbose` says so) |
| `jourfin export <file> [--production <title>] [--output <pdf>] [--screen] [--crop-marks] [--dpi <n>] [--force] [--json]` | Exports a production through the output registry: `Prepare`'s problems first, errors stop it (exit 1) unless `--force`; writes the book and, with a cover preset, `<name>-cover.pdf` |
| `jourfin template validate <folder> [--json]`, `jourfin template preview <folder>` | Checks a template package; writes its gallery preview |
| `jourfin --version`, `jourfin --help` | Version with commit; help in the language of `--lang` |
| `--mcp <file> [--read-only]` | The MCP server for AI assistants on standard input and output (docs/mcp.md): attached to the window that has the file open, else headless |
| `--from-trip <folder>` | Reserved; exit 2 saying the version it comes in |
| `--open <file>` | Hands the file to `Jourfin.Desktop` next to the command (`JOURFIN_DESKTOP` overrides the path) |

Global options: `--lang en|de` (or `JOURFIN_LANG`), `--quiet`, `--verbose`, `--json`. Data goes to standard
output, errors to standard error; colour only on a terminal and never with `NO_COLOR`.

Exit codes: 0 done (warnings included), 1 problems with errors found, 2 wrong use or not implemented yet,
3 file missing or not a Jourfin project, 4 open for writing in another Jourfin.

The texts come from `src/Jourfin.UI/Strings/{en,de}.json`, which `Jourfin.Application` embeds too, so the
command line needs no Avalonia. `tests/Jourfin.Tests/Cli` runs the built command as a separate process.

## ffmpeg

Videos, motion photo clips and HEIC need ffmpeg 6 or newer. Packages bundle the pinned build from
https://github.com/travelrepo-org/ffmpeg (`FFMPEG_RELEASE` and `FFMPEG` in `eng/package.py`). To use the same one
while developing or testing:

```sh
python3 eng/package.py --fetch-ffmpeg linux-x64 ~/.local/share/jourfin-ffmpeg
export JOURFIN_FFMPEG=~/.local/share/jourfin-ffmpeg
```

Tests that need ffmpeg skip without one; CI fetches the pinned build and sets `JOURFIN_REQUIRE_FFMPEG=1`, so they
must run there. A new ffmpeg is built by starting "Jourfin ffmpeg release" in travelrepo-org/ffmpeg with an exact
tag; then `eng/package.py` pins the new release and its checksums.

## Fixtures

The format's fixtures are folders under `tests/fixtures/<name>/`, laid out like a `.jourfin` archive without
the `mimetype` entry: `jourfin.yaml`, `document/…`, `assets/sha256/<ab>/<hash>`. To add one:

1. Create the folder with hand-written YAML; use the sample trip's places and people (AGENTS.md, "Example
   data") and tiny generated images, never real photos.
2. If the fixture documents a problem on purpose, list its codes in `expected.yaml` (`diagnostics: [code]`).
3. Add a row to the table in `docs/PROJECT_FORMAT.md` §8 saying what it proves (a test checks every fixture
   is listed there).
4. Run `dotnet test --filter Category=Conformance`. The suite picks the folder up by itself.

## Conventions

- `Directory.Build.props` holds the only copy of the version, the TravelRepo version and the repository
  URL. Lock files are committed (`RestorePackagesWithLockFile`).
- Code style follows `.editorconfig` and `dotnet format`. Files end with a newline, LF everywhere.
- Strings live in `src/Jourfin.UI/Strings/{en,de}.json`; a test checks key parity.
- Generated files (`Theme/Icons.axaml`, `Theme/Brand.axaml`, embedded built-in templates, map data) are
  produced by scripts in `eng/` and checked in; the script header names the source.
- Tests write only under a temporary directory; `JOURFIN_DATA_HOME` redirects local state.
- Property tests use [CsCheck](https://github.com/AnthonyLloyd/CsCheck); shared generators live in
  `tests/Jourfin.Tests/Generators`. A failing property prints its seed; rerun it with `CsCheck_Seed=<seed>`.
- Render tests live in `tests/Jourfin.RenderTests` and compare against `tests/Jourfin.RenderTests/refs/<rid>/`.
  Update references with `dotnet test --filter Category=Render -- --update-refs` only after inspecting the
  diff images the failing run wrote.

## Scripts

Copied from Jourfold where Jourfold has them and kept in step; each header says so. Python 3 with the standard
library unless noted.

| Script | What it does |
| --- | --- |
| `eng/version.py` | Prints the version from `Directory.Build.props`; `--codename [version]` the code name, `--travelrepo`, `--check-tag v1.2.3` for releases |
| `eng/changelog.py` | Writes `CHANGELOG.md` from `docs/releases/*.yaml`; `--check` (with `--unreleased` while the current version has no notes yet, as in CI), `--release-body` for the release workflow (needs PyYAML) |
| `eng/brand.py` | `assets/branding/*.svg` → `src/Jourfin.UI/Theme/Brand.axaml` (mark, small mark, lockups, kind marks) |
| `eng/icons.py` | `assets/icons/lucide/*.svg` (Lucide 1.51.0, as Jourfold) → `src/Jourfin.UI/Theme/Icons.axaml` |
| `eng/appicons.cs` | `dotnet run eng/appicons.cs -- assets/branding`: the PNG sizes, `jourfin.ico` and `jourfin.icns` from the marks (SkiaSharp); `--check` compares pixels instead of writing. CI checks the icons on Linux only, where they are made: Skia rasterises edge pixels differently on each system |
| `eng/wordmark.py` | `uv run --with fonttools python3 eng/wordmark.py`: the wordmark, lockups and monochrome mark from `mark.svg` and Outfit; only when the mark or the name changes |
| `eng/notices.py` | `licenses/` and `THIRD_PARTY_NOTICES.md` from the lock files and the bundled fonts and icons |
| `eng/verify.py` | License files, font hashes, release notes and `CHANGELOG.md`, and the dependency audit |
| `eng/package.py` | `--rid <rid>`: the self-contained window and command line in one folder, as `.tar.gz` (Linux, macOS `Jourfin.app`), `.zip` (Windows) and `.deb` |
| `eng/Screenshots` | `dotnet run --project eng/Screenshots -c Release -- docs/screenshots`: the README images from the real app (docs/screenshots.md) |
| `eng/windows.iss` | The Inno Setup installer from the Windows package: per user, Start menu, `.jourfin`, `jourfin://`, `jourfin` on `PATH` |

| `install/install.sh`, `install/install.ps1` | The one-line installers attached to every release (docs/install.md) |
| `.github/workflows/release.yml` | Runs when a release is published on GitHub (docs/RELEASES.md §3) |

## To release

Releases follow [RELEASES.md](RELEASES.md); [install.md](install.md) has the maintainer steps in short.

1. Feature and fix pull requests never touch the version or the release notes.
2. A release pull request from `release/<version>` holds those branches plus one release commit: `Version` in
   `Directory.Build.props`, `docs/releases/<version>.yaml` with at least one highlight in English and German,
   `CHANGELOG.md` from `python eng/changelog.py`, and anything else labelled with the version. Its description says
   which pull requests to merge first. A patch stays a patch; a new minor version only after asking.
3. For a feature release, go through [release-smoke.md](release-smoke.md) with a pre-release (`v<version>-rc.1`).
4. Merge, then publish a GitHub release with the tag `v<Version>` on `main`. The workflow does the rest and turns
   the release back into a draft with the reason if anything fails.

## CI

`.github/workflows/ci.yml` builds, tests, regenerates every generated file and fails on a difference (brand
drawings, icons, app icons, notices), runs `eng/verify.py` (with the release notes and `CHANGELOG.md`) and
packages for the runner's system, with the Windows installer on Windows (uploaded for inspection, never
released). A second job installs those packages with `install.sh` and `install.ps1` from a local mirror on all
three systems, runs `jourfin --version`, installs again, creates a project and uninstalls, checking that the
project stays. It runs on Ubuntu, Windows and macOS against the TravelRepo branch
with the same name as the current branch when it exists (never for `main`), otherwise the TravelRepo release Jourfin is pinned to (`v` plus `TravelRepoVersion`), so TravelRepo moving on to a new SDK or version does not break Jourfin's checks. The
repository variable `TRAVELREPO_REPOSITORY` can point it at a fork; it defaults to `travelrepo-org/travelrepo`.
The `standalone` job builds and tests a checkout of Jourfin alone, with TravelRepo from nuget.org and the
`packages.nuget.lock.json` files in locked mode, so that path keeps working. No job needs credentials,
Immich, a GitHub login or network beyond package restore.
