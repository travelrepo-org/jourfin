# Jourfin brand

Jourfin is Jourfold's sibling and looks like it: same palette, same type, same calm. The two must be
distinguishable at a glance in a dock, so the mark differs in its motif while keeping the family.

## Name

Jourfin. Journey, and *fin*: the end of the trip, where the story is told. Pronounced like "jour-fin".
The product name is not translated.

## Mark

Family rules from Jourfold: a route line forming the letter, canonical SVG, a compact variant that works
at 16 px, navy base with a mint highlight and the teal mid-tone, a white route line and a pin.

Jourfin's motif: a **page with a folded corner** carrying the route. The route line enters at the bottom
left, crosses the page and ends in the pin; the folded corner is mint, the page navy. Read as a page of a
book, a slide, or a frame of a film, it says "the trip, kept". The draft in `assets/branding/mark.svg` is a
starting point for a designer pass; proportions and the curve should be refined so that the mark and the
Jourfold mark sit well side by side at 32 px. The compact variant `small.svg` drops the fold detail and
thickens the route.

Lockups (mark + wordmark, light and dark) follow Jourfold's `lockup.svg` and `lockup-dark.svg` layout.
The wordmark is set in Outfit SemiBold and converted to paths, with the same tracking as Jourfold's, so
the two wordmarks read as one family. No runtime dependency on Outfit.

Generation: `eng/brand.py` (copied from Jourfold) turns the SVGs into Avalonia drawings; `eng/icons.py`
produces the platform icon sets (`.ico`, `.icns`, PNG sizes) from `mark.svg`.

## Colours

The same tokens as Jourfold, with the same values, so a user who opens both sees one family. Names and
light/dark values are in `Jourfin.UI/Theme/Tokens.axaml`, copied from Jourfold's and kept in step by a
test that compares the shared keys.

| Token | Light | Dark |
| --- | --- | --- |
| Brand.Navy | #103B5C | #EDF7FA |
| Brand.Mint | #45C4AF | #45C4AF |
| Accent | #0F7B7A | #3EC6B0 |
| Text | #0F2A3D | #E7F0F5 |
| Bg.App | #F3F6F6 | #09182A |
| Bg.Surface | #FFFFFF | #0E2135 |

Mark colours: navy #103B5C, mint #45C4AF, teal #1593A5, white.

Jourfin adds tokens for the editor only: `Canvas.Bg` (a neutral grey behind pages, #D9DEE0 light /
#071321 dark), `Canvas.PageShadow`, `Guide` (magenta for snap guides, #D6338E, the one place a saturated
non-brand colour is allowed because it must stand out over photos), `Provenance.Measured`,
`Provenance.Interpolated`, `Provenance.Inferred` (used together with line style, never alone).

The default output theme `jourfin.themes.calm` uses the brand palette; other themes are free in their
colours because they are the user's book, not the app.

## Type

Plus Jakarta Sans for the UI, bundled, the same weights and tracking rules as Jourfold's UX document §2.
Outputs may use any font; the default theme uses Plus Jakarta Sans so the first draft looks like Jourfin.

## Voice

Plain, short, human. The app talks about chapters, pages, photos and maps, not layers, nodes or assets.
"Build a first draft", not "Generate". Warnings say what is wrong and what to do.

## Do not

Gradients as decoration, glass effects, large drop shadows, startup splash screens, mobile-sized controls
on the desktop, a different palette for Jourfin "to stand out". The motif is the difference.
