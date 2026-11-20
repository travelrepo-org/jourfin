# T08 Track editor

Branch: `0.2/t08-track-editor`. Depends on: T01, T06, T07. Read: `docs/TRACKS.md` §4, `docs/JOURFIN_UX.md`
(Tracks), the mockups `Tracks`, `TrackEditor`, `TrackDraw` and `TrackImport`, OPEN_QUESTIONS #40–47.

## Goal

The person makes the route they want from what was recorded: joins one-minute files, cuts out the lunch
break, retraces a late start along photos, draws a flight, decides pauses, and sees distance and height
change as they work.

## Scope

1. **Tracks page.** Tracks with kind, span, distance, ascent and a small map; recordings not in a track; the
   drop area; the join suggestion dialog; duplicate suggestions; New track, Import.
2. **Editor.** Parts list with drag to reorder, filters with their switches, pauses with keep, collapse and
   trim; the map with the track per part and provenance, unused recordings faintly, photos as thumbnails by
   selectors (chapter, days, camera, source, tag); the profile (elevation or speed, by distance or time) with a
   range selection shared with the map; the inspector for range, part, filter or pause, with statistics.
3. **Tools.** Select a range, cut out, keep only, split, join, draw with snapping to photos and recordings,
   add a leg (from a trip journey, place to place, click to click), move and remove points, reverse, sort by
   time; undo and redo; every tool is a command from T06.
4. **Keyboard and screen readers.** Range handles and points move with the arrow keys; tools by shortcut and
   menu; the parts list and the selection are announced ("from 1.2 km to 3.8 km, 2.6 km, 41 minutes");
   provenance shown by pattern, not colour alone.
5. **Navigation.** From the Tracks page into the editor and back, from a trip item to its track, from a
   photo to the track around it; the sidebar collapses to icons in the editor when the window is narrow.
6. **Screenshots.** The capture tool adds the Tracks page and the editor with the sample trip's synthetic
   tracks; before and after images on `pr-screenshots`; README updated.

## Out of scope

Tracks in outputs (0.3), the tilted view (0.3), animation (0.4, 0.5).

## Acceptance

- Headless tests walk the three cases of TRACKS.md §10 through the UI: join, cut and trim, retrace.
- Every tool works without a mouse.
- A track with 20 000 points stays responsive while dragging a range.
- English and German layouts fit, including long place names such as Arashiyama Bamboo Grove.

## Assumptions while questions wait

Snapping radius is 24 screen pixels; a held Alt key turns snapping off.
