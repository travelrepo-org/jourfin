# T03 The `.jourfin` format

Branch: `0.1/t03-format`. Depends on: T02. Read: `docs/PROJECT_FORMAT.md` (all of it),
`docs/adr/ADR-001-single-file-project.md`, `AGENTS.md` ("Project file").

## Goal

`Jourfin.Format` reads and writes `.jourfin` files losslessly, atomically and with schemas, so that every
later feature only adds documents and fields.

## Scope

1. **Container.** ZIP with the `mimetype` entry first and stored (uncompressed), the manifest, YAML
   documents per entity or production as the format document lays out, `assets/sha256/<hash>` stored
   uncompressed, `fonts/`, embedded templates. Reading streams entries; writing goes to a temporary file
   beside the target and renames at the end (atomic save; a failed save leaves the previous file). Asset
   bytes are copied entry to entry between versions without re-encoding. A lock file beside the project
   while open (one writer); a second opener gets read-only with a reason.
2. **YAML.** YamlDotNet with explicit converters for Noda Time types, ids and units. Unknown fields and
   extension namespaces survive a read-modify-write (store them in the `Extensions` bags from T02 and
   write them back in place). Writer stability: key order fixed, no churn on untouched documents (compare
   bytes in a test).
3. **Schemas.** JSON Schema 2020-12 under `schemas/jourfin/1.0/` for every document; schema validation
   separate from semantic validation (diagnostics from T02). A test validates every fixture and every
   document the writer produces.
4. **Migrations.** `FormatVersion` in the manifest, a migration pipeline from version to version with a
   test per step; opening a newer major version fails with "made with a newer Jourfin" and the version;
   an older minor version opens and is written back in the current version only when saved.
5. **Storage modes.** Portable (originals embedded) and linked (originals referenced by source and
   relative path, with a content hash for re-linking); the mode is a manifest field chosen at creation;
   `Added files` are embedded in both modes unless a setting says otherwise.
6. **Public API.** `ProjectFile.Open(path)`, `Save(project, path)`, `SaveAs`, `Validate(path)` returning
   diagnostics, `Info(path)` (manifest and counts without loading assets), all with cancellation and
   progress.
7. **Fixtures.** `samples/minimal.jourfin` (one page, one small photo, no trip) and
   `samples/unknown-extensions.jourfin` built by a test helper from source folders in
   `tests/fixtures/` so they are reviewable as text; the binary is produced, not committed, except the
   two committed samples the README names.
8. **Tests.** Round trip of every document type; property tests for container round trips (random
   projects from T02 generators); unknown-field preservation; atomic save under a simulated failure
   (write fails half way, original intact); lock behaviour; migration steps; schema validation of writer
   output; a 2 GB-sized asset stream test that does not load the asset into memory (skipped on CI
   runners without space, run locally).

## Out of scope

Thumbnails and the SQLite cache (0.2), font bundling policy beyond the `fonts/` entry (0.4), Immich.

## Acceptance

- Open, modify one title, save: the diff between the two archives is the manifest's modified stamp and the
  one YAML document; assets are byte-identical entries.
- A project written by this version and read back equals the original (structural equality from T02),
  including an unknown top-level document and unknown fields inside known ones.
- `jourfin validate` on the two samples reports no diagnostics (T04 wires the command; the library call
  is tested here).
- `docs/PROJECT_FORMAT.md` and the schemas match; the format document's changelog has a 1.0 entry.

## Assumptions while questions wait

The lock is a sidecar file `<name>.jourfin.lock` with the process id and host; stale locks older than a
day with a dead process are taken over after a confirmation in the UI (CLI: `--force`).
