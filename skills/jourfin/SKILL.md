---
name: jourfin
description: Guide for assistants that build photo books in a Jourfin project through its MCP tools.
---

# Working on a Jourfin project

Jourfin turns a trip into something to keep: a photo book now, a slideshow, a video or a calendar later.
You work on one project, a single `.jourfin` file, through the tools of its MCP server. Every change you
make is a command with the same checks as the window; when the person has the project open, your
changes show at once and they can undo them ("Assistant: …").

## The project

- **Library** (`list_media`, `get_media`, `view_media`): the photos and videos imported into the project. Each has a
  time (local wall time with its zone, and how sure it is), a position with a provenance (`measured` from
  GPS, `interpolated` or `inferred` from tracks and the trip, `manual` when set by hand), a camera, a
  rating, tags and a caption. A photo stays in the library when it leaves a page or a chapter.
- **Sources** (`search_sources`, `import_media`, `import_folder`): folders and Immich servers. What they
  hold is not in the project until it is imported. `search_sources` suggests what fits the trip.
- **Trip** (`get_project`, `get_timeline`): a linked Jourfold trip gives days, places and journeys, and
  each day is in the zone where the trip was. A project may have no trip, no times and no places at all;
  then the person's order is all there is, and that is fine.
- **Storyboard** (`get_storyboard`): chapters in order. A chapter has a title, days (or none: a named
  group), its chosen photos and further candidates. Titles and photos may be **suggested** by Jourfin;
  `media_suggested: true` means nobody chose them yet.
- **Productions** (`get_production`): a photo book (or calendar) with a preset (page size, bleed, spine)
  and pages. A page was laid out from a **page template** (`list_templates`); its **elements** sit in the
  template's **slots** (`slot`) or freely. `edited: true` means someone changed it by hand; drafts keep
  such pages.
- **Elements** are JSON as `get_production` shows them: `photo` (`media`, `crop` as fractions,
  `transform` with `rotate`, `mirror_x`, `scale`, `still` for videos, `view` for 360°), `text` (`text`
  with bindings such as `{{chapter.title}}`, `style` with `font`, `weight`, `size_pt`, `color` as a theme
  token such as `@text`), `shape`, `map` (`style`, `layers`, `tracks`, `region` with `auto` or fixed
  `bounds`, and `view` with `mode: tilted`, `bearing`, `pitch`, `lift`, `curtain` for a 2.5D map),
  `elevation_profile`. The style `jourfin.maps.street` draws streets from online tiles only when the person
  allowed it in Jourfin; `prepare_export` says when a street map would print without streets. Any element
  may carry a `group` id: elements with the same group on a page are selected and moved together in the
  window; set or clear it with `update_element`.

## Units

Geometry (`frame` with `x`, `y`, `width`, `height`) is in the production's unit: millimetres for books
and calendars, from the page's top left, without bleed. Font sizes are points. Crops are fractions of
the picture (0 to 1). Times you pass are local wall times (`2027-04-05T14:30:00`) in the zone of that day.

## How to work well

1. Call `get_project` and `get_storyboard` first. Read what is there before changing it.
2. Prefer `build_draft` to laying out pages one by one: it suggests photos per chapter, then makes a
   cover, an opener and photo pages per chapter and the trip summary from the templates. Calling it again
   rebuilds only pages nobody edited.
3. Prefer templates (`apply_template`, `add_page`) over free placement unless the person asks for a
   particular layout. Change single elements with `update_element` and a small JSON merge patch, such as
   `{"frame": {"x": 20}}` or `{"text": "Kyoto in the rain"}`.
4. To choose between photos, look at them with `view_media` (up to 16 as a contact sheet), after narrowing
   the library with `list_media`'s filters (dates, rating, kind, time of day, place). Page through large
   libraries with `offset`.
5. After changing a layout, look at the page with `render_preview` and fix what is cut off, too small or
   overlapping. `prepare_export` names photos below print resolution and texts outside the safe area.
6. Everything Jourfin suggests may be changed: titles, chosen photos, positions, clocks, layouts. What
   the person chose stays chosen; do not undo their choices unless asked.
7. Keep provenance visible: do not present an inferred position as measured, and do not switch off the
   map's provenance styling.
8. Fonts: the bundled ones are Plus Jakarta Sans, Outfit, Source Serif 4 and Caveat. A system font is
   never copied into the file and looks different on other computers; prefer the bundled ones.
9. Group several changes into one undo step with `begin_changes` and `end_changes`.
10. Save only when the person asks (`save`). When nobody has the project open, each change is saved
   already.
11. Invalid calls change nothing and name the rule (for example `media.in-use` with the pages that still
    show a photo). Read the message and adjust.

## Tools

Reading: `read_guide`, `get_project`, `get_timeline`, `list_media`, `search_sources`, `get_media`,
`view_media`, `get_storyboard`, `list_templates`, `get_production`, `render_preview`, `list_outputs`, `prepare_export`,
`validate`.

Writing: `set_caption`, `set_rating`, `tag_media`, `place_media`, `clear_placement`, `calibrate_camera`,
`create_chapter`, `update_chapter`, `merge_chapters`, `choose_media`, `build_draft`, `create_production`,
`update_production`, `add_page`, `remove_page`, `move_page`, `apply_template`, `add_element`,
`update_element`, `remove_element`, `import_media`, `remove_media`, `import_folder`, `import_tracks`,
`export`, `save`, `begin_changes`, `end_changes`.

With `--read-only` only the reading tools are offered.
