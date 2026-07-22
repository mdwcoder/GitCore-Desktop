# Storage and cache

SQLite contains repository registration, application settings, operation metadata and regenerable cache. WAL is enabled. The cache can be deleted and rebuilt without changing a repository.

Commit pages are stored by repository, revision and offset in a transaction. Git is always consulted first; a cached page is returned only when Git cannot read that page, making it a safe offline/recovery fallback rather than a competing source of truth.

Each cached commit page stores an estimated size and last-access timestamp. Reduced Memory, Automatic and Performance modes trim least-recently-used pages to 4 MB, 24 MB and 80 MB respectively. The UI optimization action also drops its inactive diff/history projections before considering a one-off collection when the sustained process target has already been exceeded.
Commit history is paged and indexed separately from the immutable commit projections. Its page metadata has an LRU timestamp and a byte estimate so the selected memory mode can trim it without loading every commit.

Working-tree diffs use a separate `diff_chunks` table. A non-binary, complete diff is parsed once, split into 500-row JSON fragments, and each fragment has its own size and LRU timestamp. The key contains repository, path, staged/unstaged scope, format version and a state token derived from `HEAD`, the index, and (for unstaged content) file metadata plus a bounded first/last-content hash. Binary and truncated diffs are deliberately not cached as complete documents. The database can be deleted and rebuilt from Git at any time.

Automatic, Reduced Memory and Performance modes trim both commit pages and diff chunks. The UI keeps only the visible diff document in memory; SQLite chunks are rehydrated only for the requested file.

Branch-comparison summaries are cached separately by repository plus the immutable base and source tip hashes. A changed ref produces a different key and therefore forces Git to regenerate the comparison; branch names alone are never trusted for invalidation. The cache contains only the bounded 75-commit pages and up-to-500 file summaries already shown by the UI, has a 16 MB LRU ceiling (1 MB in Reduced Memory and 32 MB in Performance), and can be deleted without affecting repositories.
Sanitized operation logs are retained per repository with a physical 500-entry rotation limit; credentials and secret-bearing remote URLs are never written.
