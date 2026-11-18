JSON Schema 2020-12 documents for the `.jourfin` format version 1.0, one per document: `manifest`
(`jourfin.yaml`), `project`, `media`, `track`, `storyboard` and `production`, with shared definitions in
`common`. `Jourfin.Format` embeds them and checks every document it reads and writes. Unknown fields are
allowed everywhere, so files from newer versions validate. Trip snapshots and template manifests get their
schemas with the features that use them (0.2 and 0.3). See `docs/PROJECT_FORMAT.md`.
