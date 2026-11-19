# Building Jourfin

Install a .NET 10 SDK, Git and Python 3. `global.json` accepts any .NET 10 SDK from 10.0.100 on; CI and
releases use exactly 10.0.401 from `eng/sdk.json`. Check out TravelRepo into `../travelrepo` for local
development; Jourfin references its public projects, and without the sibling it resolves the TravelRepo
packages named by `TravelRepoVersion` in `Directory.Build.props`.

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
| `jourfin --version`, `jourfin --help` | Version with commit; help in the language of `--lang` |
| `--mcp <file>`, `--from-trip <folder>` | Reserved; exit 2 saying the version they come in (0.4, 0.2) |
| `--open <file>` | Hands the file to `Jourfin.Desktop` next to the command (`JOURFIN_DESKTOP` overrides the path) |

Global options: `--lang en|de` (or `JOURFIN_LANG`), `--quiet`, `--verbose`, `--json`. Data goes to standard
output, errors to standard error; colour only on a terminal and never with `NO_COLOR`.

Exit codes: 0 done (warnings included), 1 problems with errors found, 2 wrong use or not implemented yet,
3 file missing or not a Jourfin project, 4 open for writing in another Jourfin.

The texts come from `src/Jourfin.UI/Strings/{en,de}.json`, which `Jourfin.Application` embeds too, so the
command line needs no Avalonia. `tests/Jourfin.Tests/Cli` runs the built command as a separate process.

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

## Tooling to adopt from Jourfold

`eng/version.py`, `eng/changelog.py`, `eng/notices.py`, `eng/package.py`, `eng/brand.py`, `eng/icons.py`,
`eng/verify.py`, the install scripts and the release workflow are to be copied from Jourfold (T01, T07) and adapted
(names, bundled ffmpeg instead of MinGit, map data and templates in the package). Keep them in step where
the logic is the same; do not fork behaviour without a reason.

## CI

`.github/workflows/ci.yml` builds and tests on Ubuntu, Windows and macOS against the TravelRepo branch
with the same name as the current branch when it exists, otherwise TravelRepo's default branch. The
repository variable `TRAVELREPO_REPOSITORY` can point it at a fork; it defaults to `travelrepo-org/travelrepo`. No job needs credentials,
Immich, a GitHub login or network beyond package restore.
