# Trip fixtures

The TravelRepo trips of the tests are not committed as Git repositories (a repository inside this one would not
survive a clone). `tests/Jourfin.Tests/Trips/TripFixtures.cs` builds them into a temporary folder when a test needs
them, with TravelRepo's own writer and real Git, so they are always what the TravelRepo version in use writes:

| Trip | What it covers |
| --- | --- |
| Spring in Japan | The sample trip of `tests/example-data.yaml`: Alex and Sam, Frankfurt to Tokyo and on to Nikko, Kyoto, Nara and Osaka. Eight days, a day trip with its parts, a day part, an all-day item, an item without a day, two flights across zones, three trains, two stays, a synthetic GPX of the walk to Kegon Falls and a 1 × 1 PNG ticket. |
| Autumn in Hamburg | A weekend from Berlin across the end of summer time: a night walk at the second 02:30, a day without plans. |
| Summer in New Zealand | The Picton–Wellington ferry with a ticket, a flight to Auckland, and a flight across the date line to Vancouver. |

Everything in them is made up. The project fixtures `tokyo`, `hamburg` and `new-zealand` are these trips linked
into a project (docs/PROJECT_FORMAT.md §8). The screenshot tool (`eng/Screenshots`) links the sample trip the same way.
