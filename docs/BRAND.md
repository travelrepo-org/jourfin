# Jourfin brand

Jourfin is Jourfold's sibling and looks like it: same palette, same type, same calm. The two must be
distinguishable at a glance in a dock, so the mark differs in its motif while keeping the family.

## Name

Jourfin. Journey, and *fin*: the end of the trip, where the story is told. Pronounced like "jour-fin".
The product name is not translated.

## Mark

Family rules from Jourfold: a route line forming the letter, canonical SVG, a compact variant that works
at 16 px, navy base with a mint highlight and the teal mid-tone, a white route line and a pin.

Decided (15 Nov 2026): candidate **08, the page with Jourfold's landscape**. A page with a mint folded
corner; inside it Jourfold's own hills, mint behind and teal in front; the white route climbs from the
bottom left to the pin. Read as a page of a book, a slide or a frame, it says "the trip, kept", and next
to Jourfold's J it is unmistakably the sister. `assets/branding/mark.svg` holds it with the route as a
filled ribbon (converted from the stroke with SkiaSharp's `GetFillPath`), no transforms, arcs only in the
pin, so `brand.py` can process it as it processes Jourfold's. `small.svg` is a copy until a 16 px pass
simplifies it. Done in 0.1 (T01): `small.svg`, the 16 px pass (one hill instead of two, a route 10 units wide
instead of 6.5, a larger pin), which the 16 and 24 px icons use; `monochrome.svg`; `wordmark.svg` (Outfit
SemiBold, Jourfold's tracking of −12 units, converted to paths); `lockup.svg` and `lockup-dark.svg` laid out like
Jourfold's. All four are drawn by `eng/wordmark.py`. In the dark lockup the page turns light, as Jourfold's J
does, and the route and pin turn navy, because white on the light page would vanish.

The eight candidates considered live in `assets/branding/candidates/` and on the "Logo ideas" board of
the UI mockups:

| # | Name | Idea |
| --- | --- | --- |
| 01 | Folded page | A page with a mint folded corner and a teal horizon; the route arrives at the pin. Book, slide or frame. |
| 02 | Open book | Two leaves, navy and teal, a mint ribbon; the route crosses the gutter. |
| 03 | Film slide | A frame of film with mint sprocket holes; says video and slideshow first. |
| 04 | Postcard | A landscape card with a mint stamp; sits well beside Jourfold's upright J. |
| 05 | Route f | An app tile where the route writes a lowercase f, as Jourfold's route writes its J. |
| 06 | Stacked pages | Three fanned pages, mint, teal, navy; the front page carries the route. |
| 07 | Horizon disc | Jourfold's landscape closed into a disc: the full stop at the end of the journey. |
| 08 | Page with landscape | The folded page with Jourfold's own hills inside; the strongest family resemblance. |

The candidates draw the route as a stroke and are kept as they were for reference.

## Kind marks

The app mark never changes: the lockup in the sidebar says which app is open, and a mark that changed
with the current output would blur that (and the dock icon could not follow). Instead each output kind
brings its own **coloured mark** in the family palette, a small sibling of the app mark, and the
workspace shows it wherever a kind or an output is named: the output list under Produce in the sidebar,
the segmented control in the Pages toolbar, the Outputs cards, "used in" badges on photos, the export
dialog header, the inspector's icon square for an output. The four built-in marks are
`assets/branding/kinds/{photobook,video,slideshow,calendar}.svg`, 110 × 110 like `mark.svg`:

| Kind | Mark |
| --- | --- |
| Photo book | candidate 02, the open book with the mint ribbon |
| Video | candidate 03, the film slide |
| Slideshow | candidate 06, the fanned pages |
| Calendar | a navy page with a mint header band, two rings, teal day cells and the pin on one day |

They are drawn so they still read at 16 px (the sidebar list uses 20 px, badges 14 px). Like the app mark
they hold only filled paths: routes as ribbons, rectangles and transforms baked in, so `brand.py` and
`appicons.cs` read them without an SVG runtime. `eng/brand.py` turns them into
`DrawingImage`s (`Brand.Kind.Photobook` and so on) next to the app mark. These are the only coloured
pictograms in the chrome; navigation and actions keep Lucide's monochrome strokes, so colour means "a
thing you made", as the trip avatar does in Jourfold. An output format added later ships its mark the
same way (OUTPUTS.md §6); without one the UI shows a navy page with the pin, never another kind's mark.

Lockups (mark + wordmark, light and dark) follow Jourfold's `lockup.svg` and `lockup-dark.svg` layout.
The wordmark is set in Outfit SemiBold and converted to paths, with the same tracking as Jourfold's, so
the two wordmarks read as one family. No runtime dependency on Outfit.

Generation. Jourfold keeps the brand as canonical SVGs (`mark.svg`, `small.svg`, `monochrome.svg`,
`wordmark.svg`, `lockup.svg`, `lockup-dark.svg`); `eng/brand.py` turns mark and wordmark into Avalonia
drawings (`Theme/Brand.axaml`), `eng/macos-icon.cs` renders `jourfold.icns` from `mark.svg` with SkiaSharp,
and `eng/android-icons.py` writes the Android drawables. Jourfold's PNG sizes (`icon-32…256.png`),
`jourfold.ico` and the lockup PNGs are checked in without a generator. (`eng/icons.py` is the Lucide icon
converter, not an app-icon tool.) Jourfin derives everything from the one master: `eng/brand.py` (copied)
for the drawings and `eng/appicons.cs` (SkiaSharp, like `macos-icon.cs`) for `icon-16…512.png`,
`jourfin.ico` and `jourfin.icns` (16 and 24 px from `small.svg`); CI checks that the generated files are
current.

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
