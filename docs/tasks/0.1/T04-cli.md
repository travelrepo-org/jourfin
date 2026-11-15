# T04 Command line

Branch: `0.1/t04-cli`. Depends on: T03. Read: `docs/ARCHITECTURE.md` §9 (`Jourfin.Cli`), `docs/mcp.md`
§1 for the `--mcp` argument shape, `docs/jourfold-integration.md` §2 for `--from-trip`.

## Goal

`jourfin` is a real client of the libraries from day one, used by CI and by people who script.

## Scope

1. **Commands.** `jourfin new <file> --name <title> --storage portable|linked`, `jourfin info <file>`
   (manifest, format version, storage mode, counts, size, trips, outputs; `--json`), `jourfin validate
   <file>` (schema and semantic diagnostics, exit code 1 on errors, 0 on warnings, `--json`),
   `jourfin --version`, `jourfin --help` with the same wording as the desktop strings (the CLI reads
   `Jourfin.UI/Strings` through `Jourfin.Application`, so `--lang de` works).
2. **Reserved arguments.** `--mcp <file>` and `--from-trip <path>` parse and exit with code 2 and a one-line
   "comes in version 0.4 / 0.2" message, so the argument surface is stable; `--open <file>` for the desktop
   is routed to `Jourfin.Desktop` when present.
3. **Exit codes and output.** 0 success, 1 diagnostics with errors, 2 usage or not implemented, 3 file not
   found or not a Jourfin file, 4 locked by another process. Errors to stderr, data to stdout, no colour
   when not a terminal, `--quiet`.
4. **Application layer.** The commands call `Jourfin.Application` use cases (`CreateProject`,
   `InspectProject`, `ValidateProject`), which the desktop reuses; no logic in the CLI project itself.
5. **Tests.** Process-level tests in `tests/Jourfin.Tests` running the published CLI against the samples
   in a temporary directory: each command, each exit code, `--json` output validated against a small
   schema, German help text.

## Out of scope

`import`, `timeline`, `build`, `render`, `mcp` (later milestones).

## Acceptance

- `jourfin new`, `info`, `validate` work on all three CI runners inside the test run.
- `jourfin validate samples/unknown-extensions.jourfin` exits 0 and prints nothing without `--verbose`.
- `docs/development.md` has a "Command line" section listing the commands; the README's development
  table mentions `jourfin validate`.

## Assumptions while questions wait

The executable name is `jourfin` on all platforms (`AssemblyName`), installed beside `Jourfin.Desktop` by
the packages from T01.
