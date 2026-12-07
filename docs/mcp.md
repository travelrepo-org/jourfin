# AI assistants (MCP)

Jourfin serves one project to an AI assistant through the Model Context Protocol, the way Jourfold and
TravelRepo do. The assistant gets the same commands the user has, with the same validation, and the user
sees every change in the open window and can undo it. The server has no AI logic and never goes online.

## 1. Starting

```sh
jourfin --mcp "/home/alex/Documents/Jourfin/Spring in Japan.jourfin"
jourfin --mcp <file> --read-only
```

Jourfin shows a ready-made configuration under **Connect an AI assistant**, as Jourfold does:

```json
{
  "mcpServers": {
    "jourfin-spring-in-japan": {
      "command": "/home/alex/.local/share/jourfin-app/Jourfin.Desktop",
      "args": ["--mcp", "/home/alex/Documents/Jourfin/Spring in Japan.jourfin"]
    }
  }
}
```

## 2. Two modes, one behaviour

The project is a single file, so two processes must not write it independently. The server therefore
works in one of two modes, chosen at start and re-evaluated while it runs:

- **Attached**: a running Jourfin has the file open. The server finds its endpoint (a local socket or
  named pipe named by the file's hash under the local app data, with a per-session token in a file only
  the user can read), and forwards every tool call. The app executes it as a document command: it is
  validated, applied, shown immediately, added to undo history with the label "Assistant: …", and the
  result goes back. The app saves when the user saves, or on the assistant's `save` tool.
- **Headless**: nobody has the file open. The server loads it, applies commands in memory and saves
  atomically after each writing tool call (or batches with `begin_changes`/`end_changes`). While it holds
  the file it offers a release endpoint (`<data>/assistants/<hash>.holder.json`, a pipe and a token, readable
  only by the person). If a Jourfin window opens the file meanwhile, the window asks for it: the server closes
  an open group of changes, saves, lets go of the file and its lock, and answers; the window then opens the
  file with write access and its own endpoint, and the server forwards every further tool call there, so
  the assistant keeps its session and its changes show and undo in the window. The person sees a short
  notice ("An assistant was working on this file; it continues here"). A card left by a server that ended
  without removing it is ignored and deleted.

Either way, the assistant never sees the difference except for the `mode` field in `get_project`.

## 3. Tools

Reading:

| Tool | Purpose |
| --- | --- |
| `read_guide` | The agent guide (`skills/jourfin/SKILL.md`): concepts, units, templates, how to work well. |
| `get_project` | Title, linked trips, sources, cameras with clock basis, counts, outputs (productions) by kind, problems, unsaved changes, mode. |
| `get_timeline` | Days with schedule items, track coverage, photo counts, unplaced photos, provenance summary. |
| `list_media` | Library media with id, time, place, provenance, rating, tags, caption, chapters and pages that use it; filters by day or date range, chapter, place and radius, camera, text, unused, minimum rating, kind (photo, video, 360, live), without time or place, time of day, provenance; paged with `offset` and `limit`. |
| `search_sources` | The source catalogue (not yet imported) with the import browser's filters: date range, place and radius, camera, source, kind, minimum stars, suggested-for-trip; best first (with reasons) or by time. |
| `get_media` | One item in full, including suggestion reasons. |
| `view_media` | Pictures of library items from the local thumbnails: one large, or up to 16 as a contact sheet labelled by number and id. Nothing is downloaded. |
| `get_storyboard` | Chapters with chosen and candidate media. |
| `list_templates` | Templates by kind with parameters and supported aspects. |
| `get_production` | A production with its pages, elements and bindings. |
| `render_preview` | PNG of a page (or a spread, or a frame at time t) at a chosen width; for vision-capable assistants to check their work. |
| `list_outputs` | Available output formats, presets and capabilities. |
| `prepare_export` | The diagnostics an export would show. |
| `validate` | Problems in the whole project. |

Writing (not offered with `--read-only`):

| Tool | Purpose |
| --- | --- |
| `set_caption`, `set_rating`, `tag_media` | Metadata on media items. |
| `place_media`, `clear_placement` | Manual position for media (one, a list, or a time range), and back to the derived one (`PlaceMedia`, `ClearPlacement`). |
| `calibrate_camera` | Set a camera's clock: an offset in a zone (`SetCameraOffset`), or an anchor photo with a known time or the schedule item it was taken during (`AnchorPhoto`); two anchors give the drift. |
| `create_chapter`, `update_chapter`, `merge_chapters`, `choose_media` | Storyboard edits. |
| `build_draft` | Create or rebuild a storyboard and production from templates with options. |
| `create_production`, `update_production` | Kind, title, preset, theme. |
| `add_page`, `remove_page`, `move_page`, `apply_template` | Pages. |
| `add_element`, `update_element`, `remove_element` | Elements: geometry, transform, crop, text, style, map options; JSON merge patch. |
| `import_media` | Import items from the source catalogue into the library. |
| `remove_media` | Remove library items that no production references; refused otherwise, naming the pages. |
| `import_folder`, `import_tracks` | Add a folder source or GPX files (paths the server can read). |
| `export` | Run an output to a target path; returns diagnostics and the result path. |
| `save` | Save the project. Assistants are told to save only when asked. |
| `begin_changes` / `end_changes` | Group several calls into one undo step with one label. |

`set_timing` for slideshows and videos comes with time on pages in 0.4.

Results are compact JSON. Geometry is in the production's unit. Times are shown as local wall time with
the zone, as in TravelRepo. Every writing tool returns the validation outcome; invalid requests change
nothing and name the failed rule.

As built in 0.3 (T09): `Jourfin.Mcp` with `ModelContextProtocol.Core`; `jourfin --mcp <file> [--read-only]`
and the same arguments on the desktop executable. A window that opens a project listens on a named pipe
(a Unix socket on Linux and macOS) named by the file's hash, with a card `<app data>/assistants/<hash>.json`
that only the user can read and that holds the pipe's name and a per-session token. `--mcp` connects
when it finds a card that answers and hands over standard input and output; otherwise it opens the file
headless. Not yet: the hand-over when a window opens a file a headless server holds (the window opens it
read-only meanwhile), and the notice in the window.

## 4. Safety

- The library is the assistant's pool. The server never searches a server source (Immich and later ones)
  itself: `search_sources` answers from the catalogue the person filled by browsing in Jourfin, and from
  folder sources. Sources the person follows bring new items into the library by themselves (ROADMAP 0.6).

- Every change goes through `Jourfin.Application`'s command bus: the same validation as the UI.
- The server reaches only the project file it was started with and the paths explicitly passed to
  `import_folder`, `import_tracks` and `export`. It cannot change settings, sources' secrets or other
  projects.
- Nothing goes online. Online map styles are not rendered in `render_preview` unless the user has already
  enabled and cached them; the preview then says so.
- `--read-only` offers reading tools only, including `render_preview`.
- Undo in the app covers assistant changes; `end_changes` labels show in history.

## 5. Agent guide

`skills/jourfin/SKILL.md` is written for assistants: what a chapter, production, page, slot and binding
are; the unit system; how to use `render_preview` after layout changes; to prefer templates over free
placement unless asked; to keep provenance styling; that system fonts are never bundled and how to add a
font file instead; that everything Jourfin suggests may be changed; to save only on request. The server embeds and serves it through `read_guide`; agents working on the CLI can use it
as a skill.

## 6. Without MCP

`jourfin` on the command line offers `info`, `timeline`, `build`, `render` and `validate` on a file, so an
assistant with shell access can work on a closed project. It must not run while the project is open in
Jourfin; the CLI refuses when it finds the app's lock.
