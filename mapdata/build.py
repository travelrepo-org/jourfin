#!/usr/bin/env python3
"""Build Jourfin's bundled map data from a pinned Natural Earth release (docs/GEO.md §9).

  python3 mapdata/build.py              downloads (cached in mapdata/.cache), checks the SHA-256 of every file,
                                        simplifies and writes mapdata/naturalearth.jfmap
  python3 mapdata/build.py --check      builds into memory and fails unless the committed file is identical

Standard library only. The output is deterministic: the same sources give the same bytes.

File format (little endian, all integers unsigned LEB128 varints unless noted; ADR-004):
  magic "JFMAP1\\n", varint layer count, then per layer:
    string name, byte geometry (1 point, 2 line, 3 polygon), varint scale (110, 50, 10),
    string[] property names, varint feature count, then per feature:
      string[] property values (empty string = none),
      bbox as 4 zigzag varints of quantised degrees (min lon, min lat, max lon, max lat),
      varint part count, then per part: varint point count and the points as zigzag varint deltas of
      quantised (lon, lat), starting from (0, 0) for each part.
  Strings are a varint byte length and UTF-8. Coordinates are quantised to 1e-5 degrees.
"""
from pathlib import Path
import argparse
import hashlib
import io
import json
import math
import sys
import urllib.request

ROOT = Path(__file__).resolve().parent
CACHE = ROOT / '.cache'
OUTPUT = ROOT / 'naturalearth.jfmap'
RELEASE = 'v5.1.2'
BASE = f'https://raw.githubusercontent.com/nvkelso/natural-earth-vector/{RELEASE}/geojson/'
Q = 100000  # quantum: 1e-5 degrees

# (layer, source file, geometry, scale, simplification tolerance in degrees, properties kept, grid)
# Polygons with a grid are cut into cells of that many degrees, and lines into pieces of at most 256 points, so a
# map of a city reads only what it shows. Cut polygon edges are never stroked: coastlines are their own layer.
LAYERS = [
    ('land', 'ne_110m_land', 3, 110, 0.0, [], None),
    ('land', 'ne_50m_land', 3, 50, 0.01, [], 20),
    ('land', 'ne_10m_land', 3, 10, 0.002, [], 5),
    ('coastline', 'ne_50m_coastline', 2, 50, 0.01, [], None),
    ('coastline', 'ne_10m_coastline', 2, 10, 0.002, [], None),
    ('countries', 'ne_50m_admin_0_countries', 3, 50, 0.02, ['NAME', 'NAME_DE', 'ISO_A2', 'ADM0_A3', 'LABEL_X', 'LABEL_Y', 'MIN_LABEL'], None),
    ('borders', 'ne_50m_admin_0_boundary_lines_land', 2, 50, 0.01, [], None),
    ('borders', 'ne_10m_admin_0_boundary_lines_land', 2, 10, 0.002, [], None),
    ('regions', 'ne_10m_admin_1_states_provinces_lines', 2, 10, 0.003, ['ADM0_A3'], None),
    ('lakes', 'ne_50m_lakes', 3, 50, 0.01, ['name', 'scalerank'], None),
    ('lakes', 'ne_10m_lakes', 3, 10, 0.001, ['name', 'scalerank'], 5),
    ('rivers', 'ne_50m_rivers_lake_centerlines', 2, 50, 0.01, ['name', 'scalerank'], None),
    ('rivers', 'ne_10m_rivers_lake_centerlines', 2, 10, 0.002, ['name', 'scalerank'], None),
    ('places', 'ne_10m_populated_places', 1, 10, 0.0, ['NAME', 'NAME_DE', 'ADM0NAME', 'ISO_A2', 'TIMEZONE', 'SCALERANK', 'POP_MAX'], None),
]

# SHA-256 of every source file of the pinned release. A changed file stops the build.
SOURCES = {
    'ne_110m_land': '9e0729ee253ca7d7a5c4ae9395fb1902264c5377c52e224d13dd85010e2835d9',
    'ne_50m_land': 'e874b27a51d146452be360cafb3cc50c86001074a67d534113e6534682f9826b',
    'ne_10m_land': '1ac90796408bc6ad6911d69448485d3c4dbf2190370080368a09976e1c9f7416',
    'ne_50m_coastline': '271f1c4c1908312bac6b29d158ea1356544beafc129f260005300913aa5ea283',
    'ne_10m_coastline': '6f75ae0e0de157b14946e2255eb1f5486d9a13819032e26d4610852d296788f6',
    'ne_50m_admin_0_countries': '3e458fc036ad0a66411f2c1e6cac49c5d7bfb81cb1123bc513b22511a2b7fdeb',
    'ne_50m_admin_0_boundary_lines_land': '2faac4f6b34386f3d21b6e018cf151f241f00e5c936d44dd17d7d9bfb147fa48',
    'ne_10m_admin_0_boundary_lines_land': '74d9c16229c095fde65943a9919e337682f044bcebccb120764f38edf3b70f4a',
    'ne_10m_admin_1_states_provinces_lines': '1a1f30ccaaf4cc9c4bde34266f0b8cbb955d3a4cf254b756912255f2ec7c75b6',
    'ne_50m_lakes': 'd350b75978b26fe839b797c2c529b2fb8f47fb3983c03f4964e36d5df9378a52',
    'ne_10m_lakes': '2d036f53dedec578001c5c30c2959ee7d4eebc1306900fa4367c49929ec8f2d9',
    'ne_50m_rivers_lake_centerlines': 'f286e0ce978fde999ca2d7a78c764be08542e19b63cded52b05c12d5173ccc51',
    'ne_10m_rivers_lake_centerlines': 'bb854a900ecbd3b408df46d5e16e3e0f974ba55993f9d8b5c26e855273c0905a',
    'ne_10m_populated_places': '9b8e3de09048ef00dfc70357dbb9fa324493f214b5e0ae4daf1aa79a8d10116b',
}


def fetch(name, record):
    CACHE.mkdir(exist_ok=True)
    path = CACHE / f'{RELEASE}-{name}.geojson'
    if not path.exists():
        request = urllib.request.Request(BASE + name + '.geojson', headers={'User-Agent': 'Jourfin map data build'})
        with urllib.request.urlopen(request, timeout=120) as response:
            path.write_bytes(response.read())
    data = path.read_bytes()
    digest = hashlib.sha256(data).hexdigest()
    if record:
        SOURCES[name] = digest
    elif SOURCES[name] != digest:
        raise SystemExit(f'{name}: SHA-256 {digest} does not match the pinned {SOURCES[name]}. Delete mapdata/.cache and check the release.')
    return json.loads(data)


def simplify(points, tolerance):
    """Ramer–Douglas–Peucker on lon/lat; keeps the first and last point."""
    if tolerance <= 0 or len(points) < 3:
        return points
    keep = [False] * len(points)
    keep[0] = keep[-1] = True
    stack = [(0, len(points) - 1)]
    while stack:
        a, b = stack.pop()
        ax, ay = points[a]
        bx, by = points[b]
        dx, dy = bx - ax, by - ay
        length = math.hypot(dx, dy)
        worst, index = -1.0, -1
        for i in range(a + 1, b):
            px, py = points[i]
            d = abs(dy * px - dx * py + bx * ay - by * ax) / length if length else math.hypot(px - ax, py - ay)
            if d > worst:
                worst, index = d, i
        if worst > tolerance:
            keep[index] = True
            stack.append((a, index))
            stack.append((index, b))
    return [p for p, k in zip(points, keep) if k]


def clip_axis(ring, lo, hi, axis):
    """Clips a closed ring to lo <= coordinate[axis] <= hi (two Sutherland–Hodgman edges)."""
    def cross(a, b, v):
        t = (v - a[axis]) / (b[axis] - a[axis])
        p = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
        return (v, p[1]) if axis == 0 else (p[0], v)
    pts = ring[:-1] if ring and ring[0] == ring[-1] else ring
    for inside, v in ((lambda q: q[axis] >= lo, lo), (lambda q: q[axis] <= hi, hi)):
        out = []
        for i, cur in enumerate(pts):
            prev = pts[i - 1]
            if inside(cur):
                if not inside(prev):
                    out.append(cross(prev, cur, v))
                out.append(cur)
            elif inside(prev):
                out.append(cross(prev, cur, v))
        pts = out
        if not pts:
            return []
    return pts + pts[:1]


def pieces(parts, kind, grid):
    """One feature's parts as one or more features: cells for gridded polygons, chunks of at most 256 points for
    lines (short parts share a chunk)."""
    if kind == 2:
        out, chunk, count = [], [], 0
        for part in parts:
            for i in range(0, len(part) - 1, 255):
                piece = part[i:i + 256]
                if count + len(piece) > 256 and chunk:
                    out.append(chunk)
                    chunk, count = [], 0
                chunk.append(piece)
                count += len(piece)
        if chunk:
            out.append(chunk)
        return out
    if kind != 3 or not grid:
        return [parts]
    xs = [x for part in parts for x, _ in part]
    ys = [y for part in parts for _, y in part]
    out = []
    for cx in range(math.floor(min(xs) / grid), math.floor(max(xs) / grid) + 1):
        # Clip to the column once, then each cell of the column: far fewer points than clipping every cell.
        strips = [clip_axis(part, cx * grid, (cx + 1) * grid, 0) for part in parts]
        strips = [st for st in strips if len(st) >= 4]
        if not strips:
            continue
        for cy in range(math.floor(min(ys) / grid), math.floor(max(ys) / grid) + 1):
            cell = [clip_axis(st, cy * grid, (cy + 1) * grid, 1) for st in strips]
            cell = [c for c in cell if len(c) >= 4]
            if cell:
                out.append(cell)
    return out


def parts_of(geometry, kind):
    t, c = geometry['type'], geometry['coordinates']
    if kind == 1:
        return [[c]] if t == 'Point' else [[p] for p in c]
    if kind == 2:
        return [c] if t == 'LineString' else list(c)
    rings = c if t == 'Polygon' else [ring for polygon in c for ring in polygon]
    return list(rings)


class Writer:
    def __init__(self):
        self.out = io.BytesIO()

    def varint(self, v):
        if v < 0:
            raise ValueError(v)
        while True:
            b = v & 0x7F
            v >>= 7
            self.out.write(bytes([b | (0x80 if v else 0)]))
            if not v:
                return

    def zigzag(self, v):
        self.varint((v << 1) ^ (v >> 63) if v < 0 else v << 1)

    def string(self, s):
        data = s.encode('utf-8')
        self.varint(len(data))
        self.out.write(data)

    def byte(self, b):
        self.out.write(bytes([b]))


def value(v):
    if v is None:
        return ''
    if isinstance(v, float):
        return repr(round(v, 5)) if not v.is_integer() else str(int(v))
    return str(v)


def build(record=False):
    w = Writer()
    w.out.write(b'JFMAP1\n')
    w.varint(len(LAYERS))
    stats = []
    for name, source, kind, scale, tolerance, props, grid in LAYERS:
        data = fetch(source, record)
        features = []
        for f in data['features']:
            parts = []
            if not f.get('geometry'):
                continue
            for part in parts_of(f['geometry'], kind):
                pts = [(round(p[0] * Q), round(p[1] * Q)) for p in part]
                pts = [(x / Q, y / Q) for x, y in pts]
                pts = simplify(pts, tolerance)
                if kind == 3 and len(pts) < 4:
                    continue
                if kind == 2 and len(pts) < 2:
                    continue
                parts.append([(round(x * Q), round(y * Q)) for x, y in pts])
            if not parts:
                continue
            values = [value(f['properties'].get(p)) for p in props]
            # Cut and chunk in degrees, then quantise again, so cell edges land on the same integers.
            degrees = [[(x / Q, y / Q) for x, y in part] for part in parts]
            for piece in pieces(degrees, kind, grid):
                features.append((values, [[(round(x * Q), round(y * Q)) for x, y in part] for part in piece]))
        w.string(name)
        w.byte(kind)
        w.varint(scale)
        w.varint(len(props))
        for p in props:
            w.string(p.lower())
        w.varint(len(features))
        points = 0
        for values, parts in features:
            w.varint(len(values))
            for v in values:
                w.string(v)
            xs = [x for part in parts for x, _ in part]
            ys = [y for part in parts for _, y in part]
            for v in (min(xs), min(ys), max(xs), max(ys)):
                w.zigzag(v)
            w.varint(len(parts))
            for part in parts:
                w.varint(len(part))
                px = py = 0
                for x, y in part:
                    w.zigzag(x - px)
                    w.zigzag(y - py)
                    px, py = x, y
                points += len(part)
        stats.append(f'{name:10} 1:{scale}m  {len(features):6} features  {points:8} points')
    return w.out.getvalue(), stats


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--check', action='store_true')
    parser.add_argument('--record-hashes', action='store_true', help='print the SHA-256 of the sources instead of checking them')
    args = parser.parse_args()
    data, stats = build(record=args.record_hashes)
    if args.record_hashes:
        for k, v in SOURCES.items():
            print(f"    '{k}': '{v}',")
        return 0
    if args.check:
        if not OUTPUT.exists() or OUTPUT.read_bytes() != data:
            print('mapdata/naturalearth.jfmap is not what mapdata/build.py makes. Run: python3 mapdata/build.py', file=sys.stderr)
            return 1
        print(f'mapdata/naturalearth.jfmap is current ({len(data):,} bytes).')
        return 0
    OUTPUT.write_bytes(data)
    print('\n'.join(stats))
    print(f'Wrote {OUTPUT.relative_to(ROOT.parent)}: {len(data):,} bytes, SHA-256 {hashlib.sha256(data).hexdigest()}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
