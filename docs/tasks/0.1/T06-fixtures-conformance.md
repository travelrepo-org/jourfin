# T06 Fixtures and conformance

Branch: `0.1/t06-fixtures-conformance`. Depends on: T03 (and T04 for the CLI checks). Read:
`docs/PROJECT_FORMAT.md` §"Fixtures" and §"Compatibility", `AGENTS.md` ("Testing").

## Goal

The format is a product surface. This task builds the conformance suite that every later change to the
format must pass, and the generators that later milestones' tests reuse.

## Scope

1. **Fixture sources.** Under `tests/fixtures/<name>/` as plain folders (manifest, YAML documents, small
   assets), built into `.jourfin` files by a test helper: `minimal`, `no-trip` (photos with times, no
   trip), `no-times` (photos without any time or position; chapters named by hand), `unknown-extensions`,
   `linked` (a linked project whose originals are in a sibling folder, one missing), `two-outputs`
   (library shared by a photo book and a calendar, reference counts > 1), `older-version` (format 1.0
   written by hand with a field the 1.1 migration will add later, to prove the pipeline runs).
   Trip-based fixtures (`tokyo`, `hamburg`, `new-zealand`) come in 0.2 when `Jourfin.Trip` exists; leave
   the folder layout ready.
2. **Generators.** Property-test generators for projects, productions, pages, elements, media items and
   command sequences in a shared `Jourfin.Tests.Generators` folder, used by T02's and T03's property tests
   and by later milestones.
3. **Conformance test.** One parameterised test class that, for every fixture: opens, validates (no
   diagnostics unless the fixture declares expected codes in `expected.yaml`), round-trips, compares
   structurally, writes back and compares bytes of untouched documents, runs the migrations, and checks
   the schema of every document. Expected diagnostics are part of the fixture so a fixture can also
   document a known problem.
4. **Compatibility check.** A test that reads every committed sample from the previous tagged release
   (none yet; the test enumerates `samples/compat/` and passes when empty) so that from 0.2 on, old files
   are opened by new code in CI.
5. **Documentation.** `docs/PROJECT_FORMAT.md` lists the fixtures with what each proves; `AGENTS.md`'s
   testing section points to the suite; `docs/development.md` explains how to add a fixture.

## Out of scope

Render reference tests (0.3), trip fixtures (0.2).

## Acceptance

- `dotnet test --filter Category=Conformance` runs every fixture on all three platforms in under a minute.
- Deleting a required field from a fixture's YAML makes exactly the conformance test fail with the field
  name in the message.
- `no-times` opens, validates without errors, and its storyboard has chapters with `manual` provenance and
  no suggestions; nothing in the diagnostics asks for a time.
- Generators produce projects that T03 round-trips for 1000 cases in CI.

## Assumptions while questions wait

Fixture assets are tiny generated PNGs (solid colours with a label) so the repository stays small; real
photographs are never committed.
