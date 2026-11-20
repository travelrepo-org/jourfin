# Changelog

All notable changes to Jourfin. Generated from `docs/releases` by `python eng/changelog.py`; do not edit by hand.

## 0.1.0 “Golden Grouper” – 2026-11-20

### Highlights

- A Jourfin project keeps photo books, slideshows, videos and calendars from one shared library in a single .jourfin file. It keeps what it does not know, so a file from a newer Jourfin survives being saved by this one.
- The window works like Jourfold's: a library of your projects, chapters and outputs in the sidebar, the command palette with Ctrl+K, light and dark, English and German.

### Changes

- Projects are either portable, with the photos inside the file, or linked to the folders the photos are in.
- Every change can be undone, and the project saves itself. Saving never leaves a half-written file, and a project open in one window opens read-only in another, which says who has it.
- The jourfin command creates, inspects and checks projects, also as JSON for scripts.
- Install with one command on Linux, macOS and Windows. Jourfin looks for new versions once a day and shows what is new after an update.
