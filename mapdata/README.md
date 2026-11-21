Natural Earth for Jourfin's offline maps (docs/GEO.md §9, ADR-004).

- `build.py` downloads the pinned release (5.1.2, every file checked by SHA-256, cached in `.cache/`), simplifies
  it and writes `naturalearth.jfmap`. `python3 mapdata/build.py --check` fails unless the committed file is
  exactly what the script makes; CI runs it.
- `naturalearth.jfmap` is committed and embedded in `Jourfin.Geo`.

Natural Earth data is in the public domain (https://www.naturalearthdata.com).
