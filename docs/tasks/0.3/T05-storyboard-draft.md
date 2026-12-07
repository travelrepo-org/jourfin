# T05 Storyboard and the first draft

Branch: `0.3/t05-storyboard-draft`. Depends on: T01. Read: `docs/JOURFIN_UX.md` §4 (Storyboard),
`docs/MEDIA_SOURCES.md` §5 (suggestion scoring), `docs/GEO.md` §7 (chapters), `docs/PROJECT_FORMAT.md` §3.5,
AGENTS.md ("Suggestions, never verdicts"), OPEN_QUESTIONS #27, the mockups `Storyboard` and `Free`.

## Goal

Chapters with their best photos are suggested, the person arranges them, and "Build a first draft" lays out a
whole book from templates. Everything suggested can be changed and survives every rebuild.

## Scope

1. **Suggestion scoring** in `Jourfin.Media`: coverage of the chapter's time, variety of places, rating,
   sharpness (variance of the Laplacian on the proxy), near-duplicate and burst penalty; explainable ("picked
   for: morning, Fushimi Inari Taisha, sharp"). No face recognition and no ML model.
2. **Chapters** from the trip's days (exists), merged and split by the person; chapters without a trip are
   named groups in the person's order (free order); a "Not sorted yet" column for the rest of the library.
3. **Storyboard page**: a column per chapter with title, dates, suggested and chosen photos, map region; drag
   between chapters, reorder, merge, split, rename; suggested values marked until confirmed; "Rebuild
   suggestions" with options (photos per chapter, variety or chronology, prefer rated) that never touches
   what the person chose, removed, renamed or moved. Everything by keyboard too.
4. **Build a first draft**: a production from the storyboard: cover, a chapter opener and photo pages per
   chapter, a trip summary, using T01's filler; with a trip or in free order; a second run updates pages the
   person has not edited and leaves the edited ones.
5. **Commands** for every step, serializable, so T09's assistant can do the same.

## Out of scope

The canvas (T06), clustering and gazetteer titles without a trip (0.4).

## Acceptance

- The sample trip with its photos gives one chapter per day with three to six suggested photos each, and
  every suggestion names its reasons.
- A photo removed by hand from a chapter stays out after "Rebuild suggestions"; a renamed chapter keeps its name.
- The `no-times` fixture builds a draft in the order the person gave, without asking for a time.
