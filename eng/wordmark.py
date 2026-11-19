#!/usr/bin/env python3
"""Draw the Jourfin wordmark, the lockups and the monochrome mark from assets/branding/mark.svg and Outfit.

  uv run --with fonttools python3 eng/wordmark.py

Writes assets/branding/wordmark.svg, lockup.svg, lockup-dark.svg and monochrome.svg. The wordmark is
"Jourfin" in Outfit SemiBold converted to paths, with Jourfold's tracking (-12 units per glyph) and Jourfold's
layout (scale 0.1, baseline at 82), so the two wordmarks read as one family; the lockups place it 123 units
right of the mark and 10 down, as Jourfold's lockup.svg does. Kept in step with Jourfold's brand files; only
needed when the mark or the name changes, so CI does not run it (it needs fontTools).
"""
import re
from pathlib import Path

from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.ttLib import TTFont

ROOT = Path(__file__).resolve().parents[1]
BRAND = ROOT / 'assets' / 'branding'
FONT = ROOT / 'assets' / 'fonts' / 'Outfit-SemiBold.ttf'
NAME = 'Jourfin'
TRACKING = -12
NAVY, LIGHT = '#103b5c', '#edf7fa'


def wordmark_group(fill):
    font = TTFont(FONT)
    glyphs, cmap, metrics = font.getGlyphSet(), font.getBestCmap(), font['hmtx']
    x, parts = 0, []
    for ch in NAME:
        name = cmap[ord(ch)]
        pen = SVGPathPen(glyphs)
        glyphs[name].draw(pen)
        parts.append(f'<path transform="translate({x} 0)" d="{pen.getCommands()}"/>')
        x += metrics[name][0] + TRACKING
    return f'<g fill="{fill}" transform="translate(0 82) scale(0.1 -0.1)">' + ''.join(parts) + '</g>', x / 10


def svg(width, height, body):
    return f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width:g} {height:g}">{body}</svg>\n'


def main():
    mark = (BRAND / 'mark.svg').read_text(encoding='utf-8')
    paths = ''.join(re.findall(r'<path[^>]*/>', mark))
    group, width = wordmark_group(NAVY)
    (BRAND / 'wordmark.svg').write_text(svg(round(width, 1), 105, group), encoding='utf-8', newline='\n')
    for name, fill in (('lockup.svg', NAVY), ('lockup-dark.svg', LIGHT)):
        coloured = paths.replace(f'fill="{NAVY}"', f'fill="{fill}"')
        if fill == LIGHT:
            # On the light page of the dark lockup a white route would vanish; it turns navy there.
            coloured = coloured.replace('fill="#fff"', f'fill="{NAVY}"')
        group, width = wordmark_group(fill)
        body = coloured + '<g transform="translate(123 10)">' + group + '</g>'
        (BRAND / name).write_text(svg(round(123 + width + 2, 1), 115, body), encoding='utf-8', newline='\n')
    mono = re.sub(r'fill="#(?!fff")[0-9a-fA-F]{3,6}"', f'fill="{NAVY}"', paths)
    (BRAND / 'monochrome.svg').write_text(svg(110, 110, mono), encoding='utf-8', newline='\n')
    print('wordmark.svg, lockup.svg, lockup-dark.svg, monochrome.svg')


if __name__ == '__main__':
    main()
