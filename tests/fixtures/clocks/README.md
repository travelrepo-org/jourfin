Clocks and places (GEO.md §§3–6, T09), on the sample trip "Spring in Japan": a Sony left on German summer time in Kyoto,
calibrated against a walk up to Fushimi Inari Taisha (`basis: calibrated`, offset +7 h, a residual and a reference); a
phone that writes its offsets (`taken.offset`) with a stale fix from Kyoto Station kept aside in `gps` while the walk gives
its place; a waterproof camera without GPS dated by two photos (`basis: manual`, two `anchors`, a drift of 20 s a day);
and one of its photos placed by hand at Kiyomizu-dera. Written by `tests/Jourfin.Tests/Geo/ClocksFixture.cs`; run the tests
with `JOURFIN_UPDATE_FIXTURES=1` to write it again. The photos are generated, flat colours with EXIF.
