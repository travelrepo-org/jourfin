# T05 Desktop shell

Branch: `0.1/t05-desktop-shell`. Depends on: T01 (brand, icons, tokens), T02 (document), T03 (open and
save). Read: `docs/JOURFIN_UX.md` §§1, 2, 7, 8, 10 to 14, `docs/BRAND.md`, the UI mockups (the boards
"Start", "Collect · Photos", "About"; link in `docs/OPEN_QUESTIONS.md` #24), Jourfold's `ShellViews.cs`,
`Dialogs.About.cs`, `Dialogs.Settings.cs`, the library view and `docs/screenshots.md`.

## Goal

Jourfin opens and looks like Jourfold's sister: start screen, sidebar, header, bell, inspector, empty
pages, Settings and About, in light and dark, in English and German, with keyboard access, and a
screenshot tool that proves it.

## Scope

1. **Application wiring.** `Jourfin.Desktop` with DI as Jourfold (`Microsoft.Extensions.DependencyInjection`),
   `Jourfin.UI` with the design system (tokens from T01, `Controls.axaml` copied from Jourfold and trimmed),
   the `Icon` control, `Ui` factory and strings. `JOURFIN_DATA_HOME` redirects local state. Settings store
   in local app data (not the project). Light, Dark, System; Comfortable and Compact density; reduced
   motion honoured.
2. **Start screen.** As JOURFIN_UX §2.6: lockup bar with search, Settings, Open, New project; "Your
   projects" from the recent list (local state) with cards (cover placeholder until 0.2, kinds as pills,
   trips and photo count, storage mode and size, last opened, missing-file warning); All | Recent | From a
   trip; the New project card with Blank and From a Jourfold trip (the latter lists Jourfold trips when
   Jourfold's launcher file or `jourfold://` is found, otherwise explains; the actual import is 0.2);
   the bar shown when started with `--from-trip` (the argument is parsed; the import comes in 0.2).
3. **Project creation dialog.** Name and storage mode with the two explanations, as JOURFIN_UX §1; creates
   the file through T03 and opens it.
4. **Shell.** Sidebar 236 (lockup with version, project switcher with menu, Ctrl+K palette with the
   commands that exist, sections Collect / Arrange / Produce with count pills, Timeline item showing
   "empty" when there is nothing to line up, problems indicator, save state line, Settings); two-line
   header (title, trip chip or "No trip · link one", assistant indicator hidden until 0.4, bell, Open in
   Jourfold hidden until found, export menu, + Add, more menu); toolbar row; inspector 384 with the head
   layout (type label, subtitle, more, close, title, tabs); every page as an empty state that says what
   will appear there and offers the one action that exists (Add photos, Link a trip, New output). Window
   title and macOS menu bar as Jourfold.
5. **Bell.** Things to check (from T02 diagnostics; Show, Later, Done with the same local persistence as
   Jourfold's reminders) and Working (a background job list with progress; the save is the first job).
   Badge count; urgent marking with icon and text.
6. **Settings dialog.** Jourfold's layout; pages General (language, theme, density, reduced motion, folder
   for new projects, desktop notifications), Privacy (default export options as read-only preview of what
   0.6 adds), Advanced (data folder, logs, show ids). Other pages come with their features.
7. **About dialog.** As JOURFIN_UX §2.7, with the code names from Jourfold's list (`CodeNames.json`
   copied), build commit from `eng/version.py`, TravelRepo and Jourfold versions (Jourfold's from its
   launcher file when present), notices from `THIRD_PARTY_NOTICES.md`, Copy details.
8. **Undo and redo.** Wired to the command bus with labels in the Edit menu and Ctrl+Z / Ctrl+Shift+Z.
9. **Launcher file and desktop integration.** On start write `launcher.json` as
   `docs/jourfold-integration.md` §1; register `.jourfin` and `jourfin://` through
   `Jourfin.Infrastructure` (desktop file on Linux, registry on Windows via the installer from T01,
   Info.plist on macOS).
10. **Screenshots.** `eng/Screenshots` as Jourfold's: renders the real app headless with a synthetic
    project in a temporary data home, writes `docs/screenshots/*.png` (start, shell light, shell dark,
    about, settings, German shell); `docs/screenshots.md` with the command; README shows two of them.
11. **Tests.** Avalonia headless tests: start screen with and without recent projects; create, open,
    save; sidebar navigation; bell list; Settings and About open and close; light and dark; en and de
    with long labels; keyboard navigation through sidebar, header and inspector; the launcher file is
    written and valid JSON. String parity test en/de.

## Out of scope

Photos, sources, timeline content, storyboard, editor, outputs (0.2 and 0.3); MCP (0.4).

## Acceptance

- Start Jourfin, create a project, close it, reopen from the start screen: the file exists, validates
  with `jourfin validate`, and the shell shows its name and "Saved · portable file".
- Every control in the shell is reachable by keyboard with a visible focus; the accessibility tree
  names the sidebar items, header buttons and inspector tabs (checked with Avalonia's headless
  automation peers in tests).
- Screenshots regenerated and committed; light and dark inspected; German layout holds with the longest
  strings.
- Side by side with Jourfold at 1440 × 900 the two shells align: sidebar width, lockup position, header
  heights, inspector width (a screenshot pair is attached to the pull request).

## Assumptions while questions wait

The project switcher's avatar colour is derived from the project id (stable, from a small palette of
Jourfold-compatible soft colours) until covers exist.
