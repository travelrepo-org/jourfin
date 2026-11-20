# T10 Fixtures and compatibility for format 1.1

Branch: `0.2/t10-fixtures-compat`. Depends on: T05, T06 (alongside the others; closes the milestone).
Read: `docs/PROJECT_FORMAT.md` §§7–9, `docs/tasks/0.1/T06-fixtures-conformance.md`, `docs/EXAMPLE_DATA.md`.

## Goal

The format's new parts are held in place like the old ones: fixtures for recordings and tracks, the
migration pair, generators, and the files of the released 0.1.0 opening with the current code.

## Scope

1. **Fixtures.** `tracks` (recordings, a joined track, cuts, a drawn part, a leg, decided pauses), one
   recording fixture per format, and the pair `older-version-track` (a 1.0 file with a track document, and
   what the migration makes of it); listed in PROJECT_FORMAT §8.
2. **Generators.** `ModelGen` produces recordings and tracks with every part kind; the 1000 generated projects
   round-trip with them.
3. **Compatibility.** `samples/compat/0.1.0/` with the samples of the released 0.1.0; the compatibility test
   opens them with the current code; RELEASES.md says each release adds its samples.
4. **Example data.** Every new fixture passes `ExampleDataTests`; synthetic tracks lie along the sample trip.

## Acceptance

- The conformance suite runs every new fixture; deleting a required field of a track fails with its name.
- The migration pair converts exactly; Jourfin 0.1.0's samples open and validate.
