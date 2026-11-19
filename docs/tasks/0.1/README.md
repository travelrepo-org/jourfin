# Milestone 0.1: skeleton and format

Outcome: a Jourfin that starts, looks like Jourfold's sister, creates and opens an empty `.jourfin`
project, saves it atomically, validates it from the command line, and is built, tested and packaged by CI
on three platforms. No photos yet, no trip yet; the vertical slice of 0.2 builds on this.

Order and dependencies:

```text
T01 build, brand and tooling ──┬──> T02 Core model and commands ──> T03 Format ──> T04 CLI
                               └──> T05 Desktop shell (needs T02 for the document, T03 for open/save)
T06 fixtures and conformance (after T03; extends T03's fixtures)
T07 releases (after T01 and T05: workflow, notes, What's new, install scripts, update check)
```

T01 and T02 can start in parallel. T05 can start its views against T02 and finish open/save when T03
lands.

| Task | Branch | Summary |
| --- | --- | --- |
| [T01](T01-build-brand-tooling.md) | `0.1/t01-build-brand-tooling` | Scripts from Jourfold, brand drawings, app icons, kind icons, tokens, notices, CI green with real checks |
| [T02](T02-core-model-commands.md) | `0.1/t02-core-model-commands` | Document model, ids, units, provenance, commands with undo, diagnostics, abstractions |
| [T03](T03-format.md) | `0.1/t03-format` | `.jourfin` container, YAML documents, schemas, unknown-field preservation, atomic save, migrations |
| [T04](T04-cli.md) | `0.1/t04-cli` | `jourfin new`, `info`, `validate`, exit codes, `--mcp` and `--from-trip` reserved |
| [T05](T05-desktop-shell.md) | `0.1/t05-desktop-shell` | Start screen, sidebar, header, bell, inspector, empty pages, Settings, About, launcher file, screenshots |
| [T06](T06-fixtures-conformance.md) | `0.1/t06-fixtures-conformance` | Fixture projects, property tests, the conformance test that every later format change must pass |
| [T07](T07-releases.md) | `0.1/t07-releases` | Release workflow, notes and CHANGELOG, What's new in the app, install scripts, update check; 0.1.0 is released this way |

Decisions already made for this milestone are in `docs/OPEN_QUESTIONS.md` (#1 to #39). Do not reopen
them in a task; if one turns out to be impossible, write the problem down and ask at the checkpoint.
