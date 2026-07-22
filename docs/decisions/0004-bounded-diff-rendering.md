# ADR 0004: Diff rendering is bounded and virtual

GitCore Desktop loads a single selected file diff, limits process output and parses unified hunks into a compact document. The Avalonia diff control renders only viewport rows through `DrawingContext`; it does not create one visual control per diff line.

Future SQLite chunk caching keeps the same contract and replaces in-memory document pages without changing the renderer API.
