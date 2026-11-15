# ADR 001: A Jourfin project is one file, not a repository

Status: accepted (draft), 2026-11-15

## Context

Jourfold trips are Git repositories because trips are planned collaboratively over weeks and benefit
from variants, history and sync. A photo book is made by one person, after the trip, with gigabytes of
media that Git handles badly. People expect to double-click a file.

## Decision

A project is a single `.jourfin` ZIP container: a `mimetype` entry, YAML documents, content-addressed
stored assets, bundled fonts and copied templates (PROJECT_FORMAT.md). Saves write a new archive and
rename it into place, copying unchanged stored entries raw. There is no history inside the file; undo is
in the app, versions are copies.

## Consequences

- One file to move, back up or send. Opens anywhere Jourfin runs, with the same fonts and templates.
- Large saves are I/O bound (copying stored entries), not CPU bound; a 5 GB project saves in the time
  it takes to copy 5 GB. Linked mode exists for people who prefer small files.
- Two processes must not write the file independently; the MCP server attaches to the running app
  (ADR-003), and a second window gets the file read-only.
- A bundle folder variant (`Name.jourfin/`) remains possible as a later `mode` without changing the
  document model.
