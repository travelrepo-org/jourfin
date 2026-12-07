Packed sample projects, made from the source trees in `tests/fixtures/` by the test helper and checked
against them by `FormatContractTests.TheCommittedSamplesMatchTheirSources`. After changing a fixture, run
the tests with `JOURFIN_UPDATE_SAMPLES=1` to rewrite these files. Media here is generated, never real.

- `minimal.jourfin`: one page, one photo, no trip.
- `unknown-extensions.jourfin`: data a newer Jourfin or another tool might write; it must survive a save.
- `every-template.jourfin`: the sample trip "Spring in Japan" with its Kegon Falls track, six small generated
  photos, a photo book with a page from each book template and two calendars using every calendar template.

See `docs/PROJECT_FORMAT.md` §8.
