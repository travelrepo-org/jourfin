# ADR-004: A small varint format for the bundled map data

Status: accepted (0.2, task T01).

## Context

Jourfin draws offline maps from Natural Earth (docs/GEO.md §9). The data has to ship inside every package,
load quickly, and let a map of one city read only what it shows. Task T01 asked to decide between
FlatGeobuf and a format of our own.

## Decision

`mapdata/build.py` writes `mapdata/naturalearth.jfmap`: layers of features with string properties, a bounding
box and parts of coordinates quantised to 1e-5 degrees, stored as zigzag varint deltas. Polygons are cut into
grid cells and lines into pieces, so bounding boxes cull well. The file is embedded in `Jourfin.Geo` and read
into memory once (about 10 MB of arrays).

## Why not FlatGeobuf

FlatGeobuf brings a spatial index and wide tool support, but a reader means a dependency (or a port) for a
fixed, read-only data set of 7.6 MB that fits in memory. Our needs are a linear scan with bounding boxes and
three scales; the varint format is about 120 lines to write and 100 to read, has no dependency, and its output
is deterministic byte for byte, which CI checks.

## Consequences

- Updating Natural Earth means changing the release and the pinned hashes in `mapdata/build.py` and committing
  the new file. A test checks layers, scales and properties.
- Tools such as QGIS cannot open the file; the sources are standard GeoJSON for anyone who needs them.
- If more data comes (an offline street extract for a region, ROADMAP 1.x), it uses PMTiles behind
  `IMapTileProvider`, not this format.
