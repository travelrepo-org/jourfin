# Screenshots

The images in `docs/screenshots/` are captures of the real `App` and `MainWindow`, rendered by Avalonia
Headless with Skia (`eng/Screenshots`). They have no operating-system window frame and show no native file
dialogs or popups.

The capture tool creates three synthetic projects in a temporary data folder ("Spring in Japan" with four
outputs and five chapters named after the sample trip's cities, "Odds and ends 2026", "Weekend in
Hamburg"). Nothing is read from or written to your own settings or projects, and no network service is
contacted. Jourfold counts as not found.

## Regenerate

From the Jourfin repository, with a .NET 10 SDK:

```sh
dotnet run --project eng/Screenshots -c Release -- docs/screenshots
```

This writes `start.png`, `photos.png`, `map.png`, `trips.png`, `tracks.png`, `timeline.png`, `track-editor.png`, `storyboard.png`, `editor.png`, `calendar.png`, `shell-light.png`, `shell-dark.png`, `about.png`,
`settings.png` and `shell-de.png`, at 1440 × 900 pixels. The photos are painted by the tool (a sky, hills and a
sun in flat colours) with EXIF times and places along the sample trip; none is a real photograph. `--all` adds an empty page, the new-project and the
new-output dialog, the editor in Dark and in the other language, the export dialog, the preset editor, adding an Immich server, connecting an AI assistant, the import browser, the range dialog of a long history, the question before the online map, the Timeline in Dark and its cameras, the track editor in Dark and with the drawing tool; use it with a scratch folder. `--lang de` captures every image in German.

Open the images and check text, clipping, theme and selection before committing them. Do not edit or
retouch captures. The sample trip is built as a TravelRepo repository in the scratch folder, as the tests build it
(`tests/fixtures/trips/README.md`), and linked into the sample project, so the tool needs `git` on the PATH.

## Before and after in pull requests

A pull request that changes the interface shows it before and after (AGENTS.md): capture both from the same
commit-pinned tool, base and change, and put the images on the `pr-screenshots` branch, one folder per
pull request, never into the change itself.
