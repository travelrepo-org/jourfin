# ADR 003: The MCP server attaches to the running app when the project is open

Status: accepted (draft), 2026-11-15

## Context

TravelRepo's MCP server writes trip files directly and Jourfold notices the change through the file
system, which works because a trip is a folder of small files with a validated transaction per write. A
Jourfin project is one large file (ADR-001); two writers would corrupt it or overwrite each other, and
the user wants to see the assistant's changes live and undo them.

## Decision

`jourfin --mcp <file>` looks for a running Jourfin that has the file open (an endpoint named by the file's
hash in the local app data, with a per-session token). If found, every tool call is forwarded and
executed by the app as a normal document command: validated, applied, shown immediately, undoable with the
label "Assistant: …". If not found, the server works headless on the file with atomic saves and holds a
lock; an app that opens the file later connects to the server, takes the document over and the server
switches to forwarding. The assistant sees the same tools in both modes.

## Consequences

- Exactly one process owns the in-memory document at any time; the file has one writer.
- The command bus in `Jourfin.Application` must be fully serializable and usable without Avalonia, which
  also makes the CLI and headless tests possible.
- The IPC channel is local only (Unix domain socket or named pipe), authenticated with a token file
  readable only by the user; it carries serialized commands and results, never raw model objects.
- The handover from headless to attached is the one delicate path and gets its own integration test.
