# T09 MCP server, first version

Branch: `0.3/t09-mcp`. Depends on: T02 (render_preview), T05 (storyboard commands); reading tools can start
earlier. Read: `docs/mcp.md`, `skills/jourfin/SKILL.md`, `docs/ARCHITECTURE.md` §14, AGENTS.md ("MCP and
agents"), TravelRepo's `TravelRepo.Mcp` (the same SDK, `ModelContextProtocol.Core`).

## Goal

An AI assistant can make the book with the person: it reads the project, arranges chapters and pages,
places photos and sets clocks through the same commands the window uses, looks at its work with
`render_preview`, and every change shows in the open window and can be undone there.

## Scope

1. **`Jourfin.Mcp`** with `ModelContextProtocol.Core`; `jourfin --mcp <file> [--read-only]`.
2. **Two modes** (mcp.md §2): attached to a running Jourfin over a local socket or named pipe with a token only
   the user can read, every call executed as a document command labelled "Assistant: …"; headless with atomic
   saves after each writing call or `begin_changes`/`end_changes`; the hand-over when the window opens the file.
3. **Reading tools**: `read_guide`, `get_project`, `get_timeline`, `list_media`, `get_media`, `get_storyboard`,
   `list_templates`, `get_production`, `list_outputs`, `prepare_export`, `validate`, `render_preview` (PNG of a
   page or spread at a chosen width).
4. **Writing tools**: metadata (`set_caption`, `set_rating`, `tag_media`), `place_media`, `clear_placement`,
   `calibrate_camera`, storyboard (`create_chapter`, `update_chapter`, `merge_chapters`, `choose_media`),
   `build_draft`, productions and pages (`create_production`, `update_production`, `add_page`, `remove_page`,
   `move_page`, `apply_template`), elements (`add_element`, `update_element` as JSON merge patch,
   `remove_element`), `import_media` from the source catalogue (T07, T08), `export`, `save`.
5. **Agent guide** `skills/jourfin/SKILL.md` written out: concepts, units, templates, checking work with
   `render_preview`, keeping provenance styling, fonts, suggestions are changeable, save only when asked.
6. **"Connect an AI assistant"** in Settings with the ready configuration, as Jourfold shows it.
7. **Safety**: only the given file and the paths passed to import and export; no settings, no secrets, nothing
   online; `--read-only` offers reading tools only.
8. **Tests**: every tool through the protocol in memory, headless and attached; an invalid call changes
   nothing and names the rule; undo in the window covers assistant changes.

## Out of scope

Time tools for slideshows (0.4).

## Acceptance

- In a scripted session an assistant builds a first draft of the sample trip, moves a photo, writes a
  caption, checks a page with `render_preview` and exports the PDF, headless and attached, with the same result.
- The skill and docs/mcp.md list exactly the tools the server offers (a test compares them).
