# T02 Core document model and commands

Branch: `0.1/t02-core-model-commands`. Depends on: nothing (T01 helps for CI). Read:
`docs/ARCHITECTURE.md` §§4 to 7 and §21, `docs/PROJECT_FORMAT.md`, `docs/GEO.md` §13, `AGENTS.md`
("Suggestions, never verdicts", "Keeping the future open").

## Goal

`Jourfin.Core` holds the document model and the command pipeline that every client (desktop, CLI, MCP)
uses. It is pure: no Avalonia, no SkiaSharp, no YAML, no I/O.

## Scope

1. **Identity and units.** `EntityId` (UUID v7, typed per entity kind), `Millimetres`, `Pixels`, `Seconds`,
   `Rect`, `Transform3` (perspective), `Provenance` (`measured`, `interpolated`, `inferred`, `manual`) and
   `TimeBasis` (`utc`, `zoned`, `local-calibrated`, `local-uncalibrated`, `day`, `unknown`). Noda Time
   for all instants and zones.
2. **Document model.** `Project` with `trips[]`, `sources[]` (including the implicit `added` source),
   `library` (media items with references), `tracks[]`, `storyboard` (chapters with provenance per
   title and boundary, chosen and suggested media), `productions[]` (kinds `photobook`, `slideshow`,
   `video`, `calendar`; pages or scenes; slots; elements; bindings), `fonts`, `settings`. Every entity
   keeps an `Extensions` bag for unknown fields and extension namespaces. Library semantics as the
   format document: a media item is referenced by productions, removal is allowed only when the
   reference count is zero, and the model exposes `UsedIn(mediaId)`.
3. **Commands.** `IDocumentCommand` records: validated against the document, serializable (entity ids,
   never indexes or file names), with `Apply` and `Revert` producing the inverse, a human label key, and
   an origin (`user`, `assistant`, `rebuild`). A `CommandBus` with undo and redo stacks, grouping
   (one undo step for a template rebuild), observers (the MCP server and the UI subscribe), and a
   `DocumentChanged` event with the ids touched. Commands for 0.1: create project, set title, set storage
   mode, add and remove a trip link (data only), add and remove a production, add and remove a chapter,
   rename, reorder; the rest comes with the features.
4. **Diagnostics.** `Diagnostic` with a stable code, severity (`error` blocks export, `warning` informs,
   `info`), the entity it is about and a message key with arguments. The problems list of the UI and the
   `validate` command both read these.
5. **Abstractions.** `IOutputFormat` (with `Kind`, `IconKey`, `OutputCapabilities`, `Prepare`,
   `RenderAsync`), `IMediaSource`, `ITemplateCatalog`, `IMapStyle`, `ITripSource`, `IPeopleProvider`,
   `IGazetteer`, `IVideoEncoder` as interfaces with documentation; no implementations in Core. A registry
   type that the composition roots fill.
6. **Suggestions.** A `Suggested<T>` wrapper (value, provenance, confidence, reason key) used for chapter
   titles, boundaries, chosen media and map regions; overriding keeps the suggestion as history so a
   rebuild never overwrites a user value. Test this invariant explicitly.
7. **Tests.** xUnit v3 in `tests/Jourfin.Tests`: command apply and revert round trips for every command,
   grouping, serializable commands (`System.Text.Json` round trip), reference counting of the library,
   the suggestion override invariant, and property tests (FsCheck or CsCheck, as Jourfold uses) for
   command sequences (undo all leaves the document equal to the start).

## Out of scope

Serialization to YAML (T03), geo fusion (0.2), rendering (0.3), any UI.

## Acceptance

- `Jourfin.Core` references only `NodaTime` and the BCL; an architecture test asserts it (as Jourfold's
  boundary tests do).
- Every command type has apply, revert and serialization tests; undo and redo of a random command
  sequence returns to the initial document (property test, 1000 cases).
- Removing a referenced media item fails with a diagnostic that names where it is used; removing an
  unreferenced one succeeds.
- A suggestion overridden by the user survives `ApplySuggestions` with new suggestions.
- Public types are documented with XML comments; `docs/ARCHITECTURE.md` §4 to §7 match the code (update
  the document where the code had to differ, and say so in the pull request).

## Assumptions while questions wait

Page elements are a closed set in 0.1 (`photo`, `video`, `text`, `map`, `shape`, `calendar_grid`; video and
360° fields as VIDEO_AND_360.md) with an
`Extensions` bag; new element kinds come with the template language in 0.3.
