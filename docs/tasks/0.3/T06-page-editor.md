# T06 Page editor

Branch: `0.3/t06-page-editor`. Depends on: T02, T03, T05. Read: `docs/JOURFIN_UX.md` §4 (Pages editor) and
§10 (keyboard and accessibility), `docs/BRAND.md`, AGENTS.md ("Desktop app"), the mockups `Editor` and `EditorDark`.

## Goal

Every page of a draft can be finished by hand: photos moved, cropped and swapped, texts written with
bindings, maps and 360° views adjusted, pages added from the gallery, all with the mouse or the keyboard.

## Scope

1. **Canvas** on the Pages page: the page or spread at its aspect, drawn by T02's renderer from proxies,
   zoom and pan, rulers in mm or px, snapping to grid, guides and other elements, spacing guides; bleed and
   safe area shown.
2. **Filmstrip**: page thumbnails, drag to reorder, add from the template gallery (filtered by aspect),
   duplicate, delete.
3. **Elements**: select, multi-select, group; move (arrows: 1 unit, Shift 10, Ctrl fine), resize with aspect
   lock, rotate, mirror; crop mode (double-click or Enter: pan and zoom the image in its frame); everything
   also as numbers in the inspector; swap a photo by dropping one from the tray.
4. **Templates on a page**: "Apply template" keeps elements the person moved unless "Reset to template";
   switching keeps photos by slot preference.
5. **Text**: inline editing, the font chooser (project fonts, then system fonts with the note and "Add a font
   file"), bindings inserted from a menu and shown as chips.
6. **Map element**: style, region (auto, fixed, follow the chapter), layers, provenance styling; region by
   dragging and zooming on the element. **360°**: view switch, drag to look around, numbers in the
   inspector. **Stills**: the frame picker.
7. **Accessibility**: elements announced ("Photo 2 of 3, Fushimi Inari Taisha"), every operation by keyboard,
   focus visible, state never by colour alone; light and dark; English and German.
8. **Tests**: headless tests of move, resize, crop, text and template switching by keyboard; a page with 40
   elements stays responsive.

## Out of scope

Perspective transform (0.4), time on pages (0.4).

## Acceptance

- A page of the first draft can be changed in every listed way without the mouse, and every change is one
  undo step.
- Moving a photo and then applying another template keeps the photo where it was moved.
- Screenshots of the editor in light and dark, English and German, on the sample trip.
