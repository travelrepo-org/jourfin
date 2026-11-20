# Example data

Examples, tests, fixtures, samples, screenshots, mockups and documentation use only made-up data in a fixed
set of places (AGENTS.md, "Example data"). The rules are the same as Jourfold's and TravelRepo's. The list
itself is in [`tests/example-data.yaml`](../tests/example-data.yaml), so Jourfin needs neither sibling to follow it:

- the 21 cities with their country, time zone and centre, and the radius that counts as "in and around"
  (80 km: stations, airports, sights and day trips);
- the other allowed zones (UTC, `Etc/GMT±n`), the currencies (EUR, JPY, NZD, CAD, USD; KWD for three decimals;
  XTS, XXX, XAU, XAG for tests that need more), the people (Alex and Sam), GitHub handles that do not exist
  (`alex-travels`, `sam-travels`) and the reserved e-mail domains;
- the sample trip "Spring in Japan", day by day, with its places and coordinates, transcribed from Jourfold's
  `src/Jourfold.Application/SampleTrip.cs`.

`ExampleDataTests` checks the whole repository against the list on every test run: coordinates must lie near
an allowed city (or beyond the polar circle, where no destination is meant), and time zones, currencies,
e-mail addresses and the GitHub accounts in tests and samples must be allowed ones. Place names cannot be
checked by machine; reviews do that.

## In Jourfin

- **Photos** in fixtures are tiny generated images in flat colours, never real photographs. Their EXIF times
  and positions are made up along the sample trip.
- **Recordings and tracks** are synthetic: lines along the sample trip's places (the walk to Kegon Falls, the
  gates of Fushimi Inari Taisha, Nara Park), generated or drawn, never exported from a real device. Device and
  camera names are product names, never someone's device.
- **Dates**: Jourfold's sample trip starts six weeks from today. Jourfin's fixtures use fixed dates in 2027 so
  that they do not change; the days follow the sample trip's order (day 0 the flight from Frankfurt, day 3
  Nikko, day 4 Kyoto, day 6 Nara, day 7 the flight home from Kansai Airport).
- **Edge cases** the sample trip does not cover go into the other places: a date-line crossing between Tokyo
  and Vancouver, the ferry from Picton to Wellington, St. John's for a half-hour offset, Hamburg and Paris for
  daylight saving time.

## Keeping it in step

When Jourfold's AGENTS.md or sample trip changes, change `tests/example-data.yaml` and the "Example data"
section of AGENTS.md in the same way. A test fails if a city goes missing from the list.
