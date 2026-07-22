# Diff viewer

The implemented v0.1 path requests a single selected working-tree file using `git diff --no-ext-diff --no-color --find-renames -- <path>`, or `--cached` for staged content. Git process output is bounded to 4 MiB and parsing is additionally capped at 30,000 render rows.

`UnifiedDiffParser` preserves hunk line numbers, additions, deletions, context and metadata. `DiffViewerControl` paints only the rows covered by its viewport and the UI owns a simple offset slider. Binary diffs show metadata rather than attempting text rendering.

Complete non-binary working-tree diffs are persisted as independently evictable 500-row `DiffChunk` ranges in SQLite. The viewer still keeps only the active document and paints visible rows; cache modes trim persisted chunks alongside history pages.
