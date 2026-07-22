# ADR 0002: SQLite cache is regenerable

SQLite stores repository registrations, managed stash metadata, recovery points, operation audit metadata and cache quotas. Git refs, objects and working trees remain authoritative.

The database uses direct `Microsoft.Data.Sqlite`, WAL mode and schema migrations. It can be deleted and rebuilt without altering any user repository or private SSH key.
