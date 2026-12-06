# T01 Templates

Branch: `0.3/t01-templates`. Depends on: nothing in 0.3. Read: `docs/TEMPLATES.md`, `docs/PROJECT_FORMAT.md`
§3.6 (productions, pages, elements), §4 (fonts) and §5 (embedded templates), `docs/BRAND.md`, the mockups `Editor` and
`Produce`.

## Goal

Pages come from declarative templates, built-in and the user's own, and a template becomes a page by
resolving its layout and bindings into elements. Nothing in the renderer, the editor or the outputs knows a
template by name.

## Scope

1. **Packages and precedence** (`Jourfin.Templates`): page, element, theme, preset, map-style (exists),
   motion and transition kinds read from `template.yaml`; the project's embedded templates, then the user
   templates folder (hot-reloaded), then the built-in ones embedded at build. Version pins per project and
   "Update template".
2. **Schema and checks**: `template.schema.json`, semantic checks (slot ids, areas inside the grid,
   parameters that exist, map styles that exist, aspects, a fallback for every text whose bindings may be
   empty); `jourfin template validate` and `jourfin template preview` (writes `preview.svg`).
3. **Layout resolver**: grid and absolute slots, lengths in mm, pt, px and %, gaps and margins, gutter-safe
   areas for spreads, variants by photo count, `visible` and value expressions with the documented
   functions (`format_date`, `upper`, `join`, `count`, `km`); no loops, no code. A page and a production
   become elements with frames in the production's unit.
4. **Bindings** from the trip snapshot, the chapter, the page, the media, the production and statistics
   (including the track statistics of 0.2); empty without a trip, so every template still renders.
5. **Filler**: picks media for slots by the slot's `prefer` hints (orientation, rating, kind) and the
   chapter's chosen media; keeps what the user placed.
6. **Built-in set**: cover (with map), chapter opener with map, one to four photos (variants), text page,
   trip summary; the default theme `jourfin.themes.calm` gains type, spacing and radii; presets A4 landscape
   and portrait, A3, square 21 and 30 cm with 3 mm bleed, home printing without bleed. All texts in English
   and German.
7. **Format**: embedded templates in the project (PROJECT_FORMAT §5) with their versions; a fixture.

## Out of scope

Rendering (T02), the gallery in the editor (T06), motion and transitions in use (0.4).

## Acceptance

- Every built-in template resolves for every aspect it declares, with and without a trip, and fills from
  a chapter of the sample trip.
- A user template copied into the templates folder appears without a restart and wins over a built-in one
  of the same id; a project that embeds a template opens with it on another computer.
- `jourfin template validate` names the slot and the rule for each broken template in the tests' set.

## Fonts

Bundled for books (OPEN_QUESTIONS #51): Plus Jakarta Sans and Outfit (already in `assets/fonts`), Source Serif 4
and Caveat, each with its SIL Open Font License text in `assets/fonts` and in the About window's notices.
