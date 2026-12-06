A 1.0 file with two tracks as 1.0 wrote them (`type: track` with points), on the sample trip's day in Nikko: the walk to
Toshogu Shrine from a watch with its GPX original and a field this version does not know, and the Kegon Falls walk in two
segments without heights at first. `older-version-track-migrated` is what the 1.0 → 1.1 step makes of it, saved as 1.1:
each track becomes a recording with the points and a track of the same id with one recording part; the new ids are derived
from the track's. `MigrationPairTests` checks that the step gives exactly that, byte for byte.
