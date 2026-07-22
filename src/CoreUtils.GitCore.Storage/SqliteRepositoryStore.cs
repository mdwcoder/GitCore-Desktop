using System.Text.Json;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;
using Microsoft.Data.Sqlite;

namespace CoreUtils.GitCore.Storage;

/// <summary>SQLite-backed repository registry. The database can be rebuilt without affecting Git repositories.</summary>
public sealed class SqliteRepositoryStore : IRepositoryStore, IDisposable
{
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>Creates a store backed by the supplied SQLite file.</summary>
    public SqliteRepositoryStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
        }.ToString();
    }

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "PRAGMA busy_timeout=5000;", cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    applied_at TEXT NOT NULL
                );
                """, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS repositories (
                    id TEXT PRIMARY KEY,
                    path TEXT NOT NULL UNIQUE,
                    git_directory TEXT NOT NULL,
                    common_git_directory TEXT NOT NULL,
                    display_name TEXT NOT NULL,
                    is_trusted INTEGER NOT NULL,
                    last_opened_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_repositories_last_opened ON repositories(last_opened_at DESC);
                """, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS operation_log (
                    id TEXT PRIMARY KEY,
                    repository_id TEXT NOT NULL,
                    operation_type TEXT NOT NULL,
                    command_sanitized TEXT NOT NULL,
                    outcome TEXT NOT NULL,
                    exit_code INTEGER NOT NULL,
                    started_at TEXT NOT NULL,
                    duration_ms INTEGER NOT NULL,
                    head_before TEXT NULL,
                    head_after TEXT NULL,
                    FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE
                );
                """, cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, "INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(1, $now);", cancellationToken, ("$now", DateTimeOffset.UtcNow.ToString("O"))).ConfigureAwait(false);
            await ExecuteAsync(connection, """
                CREATE TABLE IF NOT EXISTS temporary_saves (
                    id TEXT PRIMARY KEY,
                    repository_id TEXT NOT NULL,
                    marker TEXT NOT NULL UNIQUE,
                    stash_object_id TEXT NOT NULL,
                    origin_branch TEXT NOT NULL,
                    origin_head TEXT NOT NULL,
                    description TEXT NOT NULL,
                    created_at TEXT NOT NULL,
                    includes_untracked INTEGER NOT NULL,
                    state TEXT NOT NULL,
                    FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_temporary_saves_repository_created ON temporary_saves(repository_id, created_at DESC);
                CREATE TABLE IF NOT EXISTS recovery_points (
                    id TEXT PRIMARY KEY,
                    repository_id TEXT NOT NULL,
                    operation_type TEXT NOT NULL,
                    recovery_ref TEXT NOT NULL UNIQUE,
                    head_before TEXT NOT NULL,
                    head_after TEXT NULL,
                    created_at TEXT NOT NULL,
                    completed_at TEXT NULL,
                    state TEXT NOT NULL,
                    FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_recovery_points_repository_created ON recovery_points(repository_id, created_at DESC);
                CREATE TABLE IF NOT EXISTS app_settings (key TEXT PRIMARY KEY, value_json TEXT NOT NULL, updated_at TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS cache_entries (cache_key TEXT PRIMARY KEY, repository_id TEXT NOT NULL, category TEXT NOT NULL, size_bytes INTEGER NOT NULL, accessed_at TEXT NOT NULL, expires_at TEXT NULL, FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_cache_entries_repository_accessed ON cache_entries(repository_id, accessed_at);
                CREATE TABLE IF NOT EXISTS git_identities (id TEXT PRIMARY KEY, name TEXT NOT NULL, user_name TEXT NOT NULL, email TEXT NOT NULL, provider_host TEXT NULL);
                CREATE TABLE IF NOT EXISTS repository_identity_rules (id TEXT PRIMARY KEY, git_identity_id TEXT NOT NULL, host TEXT NULL, owner TEXT NULL, repository_name TEXT NULL, local_path_prefix TEXT NULL, priority INTEGER NOT NULL, FOREIGN KEY(git_identity_id) REFERENCES git_identities(id) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_repository_identity_rules_priority ON repository_identity_rules(priority DESC);
                CREATE TABLE IF NOT EXISTS branch_presets (id TEXT PRIMARY KEY, prefix TEXT NOT NULL, display_name TEXT NOT NULL, is_enabled INTEGER NOT NULL, is_builtin INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS ssh_identities (id TEXT PRIMARY KEY, git_identity_id TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL, user_name TEXT NOT NULL, alias TEXT NOT NULL UNIQUE, private_key_path TEXT NOT NULL, public_key TEXT NOT NULL, fingerprint TEXT NOT NULL, FOREIGN KEY(git_identity_id) REFERENCES git_identities(id) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_ssh_identities_git_identity ON ssh_identities(git_identity_id);
                CREATE TABLE IF NOT EXISTS cached_commits (repository_id TEXT NOT NULL, hash TEXT NOT NULL, tree_hash TEXT NOT NULL, subject TEXT NOT NULL, body TEXT NOT NULL, author_name TEXT NOT NULL, author_email TEXT NOT NULL, authored_at TEXT NOT NULL, parents TEXT NOT NULL, refs TEXT NOT NULL, PRIMARY KEY(repository_id, hash), FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE);
                CREATE TABLE IF NOT EXISTS cached_commit_pages (repository_id TEXT NOT NULL, revision TEXT NOT NULL, page_skip INTEGER NOT NULL, ordinal INTEGER NOT NULL, hash TEXT NOT NULL, PRIMARY KEY(repository_id, revision, page_skip, ordinal), FOREIGN KEY(repository_id, hash) REFERENCES cached_commits(repository_id, hash) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_cached_commit_pages_lookup ON cached_commit_pages(repository_id, revision, page_skip, ordinal);
                CREATE TABLE IF NOT EXISTS cached_commit_page_metadata (repository_id TEXT NOT NULL, revision TEXT NOT NULL, page_skip INTEGER NOT NULL, size_bytes INTEGER NOT NULL, accessed_at TEXT NOT NULL, PRIMARY KEY(repository_id, revision, page_skip), FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_cached_commit_page_metadata_accessed ON cached_commit_page_metadata(accessed_at);
                CREATE TABLE IF NOT EXISTS diff_chunks (
                    repository_id TEXT NOT NULL,
                    path TEXT NOT NULL,
                    staged INTEGER NOT NULL,
                    state_token TEXT NOT NULL,
                    format_version INTEGER NOT NULL,
                    ordinal INTEGER NOT NULL,
                    start_line INTEGER NOT NULL,
                    payload_json TEXT NOT NULL,
                    size_bytes INTEGER NOT NULL,
                    accessed_at TEXT NOT NULL,
                    PRIMARY KEY(repository_id, path, staged, state_token, format_version, ordinal),
                    FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_diff_chunks_accessed ON diff_chunks(accessed_at);
                CREATE INDEX IF NOT EXISTS ix_diff_chunks_lookup ON diff_chunks(repository_id, path, staged, state_token, format_version, ordinal);
                CREATE TABLE IF NOT EXISTS cached_branch_comparisons (
                    repository_id TEXT NOT NULL,
                    base_tip TEXT NOT NULL,
                    source_tip TEXT NOT NULL,
                    payload_json TEXT NOT NULL,
                    size_bytes INTEGER NOT NULL,
                    accessed_at TEXT NOT NULL,
                    PRIMARY KEY(repository_id, base_tip, source_tip),
                    FOREIGN KEY(repository_id) REFERENCES repositories(id) ON DELETE CASCADE
                );
                CREATE INDEX IF NOT EXISTS ix_cached_branch_comparisons_accessed ON cached_branch_comparisons(accessed_at);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(2, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(3, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(4, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(5, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(6, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(7, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(8, $now);
                INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES(9, $now);
                """, cancellationToken, ("$now", DateTimeOffset.UtcNow.ToString("O"))).ConfigureAwait(false);
            await EnsureColumnAsync(connection, "operation_log", "exit_code", "INTEGER NOT NULL DEFAULT 0", cancellationToken).ConfigureAwait(false);
            await EnsureColumnAsync(connection, "operation_log", "head_before", "TEXT NULL", cancellationToken).ConfigureAwait(false);
            await EnsureColumnAsync(connection, "operation_log", "head_after", "TEXT NULL", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task UpsertRepositoryAsync(Repository repository, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO repositories(id, path, git_directory, common_git_directory, display_name, is_trusted, last_opened_at)
                VALUES($id, $path, $gitDirectory, $commonGitDirectory, $displayName, $trusted, $lastOpened)
                ON CONFLICT(path) DO UPDATE SET
                    git_directory = excluded.git_directory,
                    common_git_directory = excluded.common_git_directory,
                    display_name = excluded.display_name,
                    is_trusted = excluded.is_trusted,
                    last_opened_at = excluded.last_opened_at;
                """;
            command.Parameters.AddWithValue("$id", repository.Id.Value.ToString("D"));
            command.Parameters.AddWithValue("$path", repository.Path);
            command.Parameters.AddWithValue("$gitDirectory", repository.GitDirectory);
            command.Parameters.AddWithValue("$commonGitDirectory", repository.CommonGitDirectory);
            command.Parameters.AddWithValue("$displayName", repository.DisplayName);
            command.Parameters.AddWithValue("$trusted", repository.IsTrusted ? 1 : 0);
            command.Parameters.AddWithValue("$lastOpened", repository.LastOpenedAt.ToString("O"));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    /// <inheritdoc />
    public Task DeleteRepositoryAsync(RepositoryId repositoryId, CancellationToken cancellationToken) =>
        WriteAsync("DELETE FROM repositories WHERE id = $id;", cancellationToken, ("$id", repositoryId.Value.ToString("D")));

    /// <inheritdoc />
    public async Task<IReadOnlyList<Repository>> GetRecentRepositoriesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, path, git_directory, common_git_directory, display_name, is_trusted, last_opened_at
            FROM repositories ORDER BY last_opened_at DESC LIMIT 50;
            """;
        var repositories = new List<Repository>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var id) || !DateTimeOffset.TryParse(reader.GetString(6), out var openedAt))
            {
                continue;
            }

            repositories.Add(new Repository(new RepositoryId(id), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt64(5) != 0, openedAt));
        }

        return repositories;
    }

    /// <inheritdoc />
    public Task SaveTemporarySaveAsync(TemporarySave temporarySave, CancellationToken cancellationToken) =>
        WriteAsync("""
            INSERT INTO temporary_saves(id, repository_id, marker, stash_object_id, origin_branch, origin_head, description, created_at, includes_untracked, state)
            VALUES($id, $repositoryId, $marker, $stashObjectId, $originBranch, $originHead, $description, $createdAt, $includesUntracked, $state)
            ON CONFLICT(id) DO UPDATE SET stash_object_id = excluded.stash_object_id, description = excluded.description, state = excluded.state;
            """, cancellationToken,
            ("$id", temporarySave.Id.ToString("D")), ("$repositoryId", temporarySave.RepositoryId.Value.ToString("D")), ("$marker", temporarySave.Marker),
            ("$stashObjectId", temporarySave.StashObjectId), ("$originBranch", temporarySave.OriginBranch), ("$originHead", temporarySave.OriginHead),
            ("$description", temporarySave.Description), ("$createdAt", temporarySave.CreatedAt.ToString("O")), ("$includesUntracked", temporarySave.IncludesUntracked ? 1 : 0), ("$state", temporarySave.State.ToString()));

    /// <inheritdoc />
    public async Task<IReadOnlyList<TemporarySave>> GetTemporarySavesAsync(RepositoryId repositoryId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, marker, stash_object_id, origin_branch, origin_head, description, created_at, includes_untracked, state FROM temporary_saves WHERE repository_id = $repositoryId ORDER BY created_at DESC;";
        command.Parameters.AddWithValue("$repositoryId", repositoryId.Value.ToString("D"));
        var saves = new List<TemporarySave>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var id) || !DateTimeOffset.TryParse(reader.GetString(6), out var createdAt) || !Enum.TryParse<TemporarySaveState>(reader.GetString(8), out var state)) continue;
            saves.Add(new TemporarySave(id, repositoryId, reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), createdAt, reader.GetInt64(7) != 0, state));
        }

        return saves;
    }

    /// <inheritdoc />
    public Task UpdateTemporarySaveStateAsync(Guid temporarySaveId, TemporarySaveState state, CancellationToken cancellationToken) =>
        WriteAsync("UPDATE temporary_saves SET state = $state WHERE id = $id;", cancellationToken, ("$state", state.ToString()), ("$id", temporarySaveId.ToString("D")));

    /// <inheritdoc />
    public Task SaveRecoveryPointAsync(RecoveryPoint recoveryPoint, CancellationToken cancellationToken) =>
        WriteAsync("""
            INSERT INTO recovery_points(id, repository_id, operation_type, recovery_ref, head_before, head_after, created_at, completed_at, state)
            VALUES($id, $repositoryId, $operation, $recoveryRef, $headBefore, $headAfter, $createdAt, $completedAt, $state)
            ON CONFLICT(id) DO UPDATE SET head_after = excluded.head_after, completed_at = excluded.completed_at, state = excluded.state;
            """, cancellationToken,
            ("$id", recoveryPoint.Id.ToString("D")), ("$repositoryId", recoveryPoint.RepositoryId.Value.ToString("D")), ("$operation", recoveryPoint.Operation.ToString()),
            ("$recoveryRef", recoveryPoint.RecoveryRef), ("$headBefore", recoveryPoint.HeadBefore), ("$headAfter", (object?)recoveryPoint.HeadAfter ?? DBNull.Value),
            ("$createdAt", recoveryPoint.CreatedAt.ToString("O")), ("$completedAt", (object?)recoveryPoint.CompletedAt?.ToString("O") ?? DBNull.Value), ("$state", recoveryPoint.State));

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecoveryPoint>> GetRecoveryPointsAsync(RepositoryId repositoryId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, operation_type, recovery_ref, head_before, head_after, created_at, completed_at, state FROM recovery_points WHERE repository_id = $repositoryId ORDER BY created_at DESC;";
        command.Parameters.AddWithValue("$repositoryId", repositoryId.Value.ToString("D"));
        var points = new List<RecoveryPoint>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var id) || !Enum.TryParse<RepositoryOperationKind>(reader.GetString(1), out var operation) || !DateTimeOffset.TryParse(reader.GetString(5), out var createdAt)) continue;
            DateTimeOffset? completedAt = reader.IsDBNull(6) || !DateTimeOffset.TryParse(reader.GetString(6), out var parsedCompletedAt) ? null : parsedCompletedAt;
            points.Add(new RecoveryPoint(id, repositoryId, operation, reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), createdAt, completedAt, reader.GetString(7)));
        }

        return points;
    }

    /// <inheritdoc />
    public Task CompleteRecoveryPointAsync(Guid recoveryPointId, string? headAfter, string state, CancellationToken cancellationToken) =>
        WriteAsync("UPDATE recovery_points SET head_after = $headAfter, completed_at = $completedAt, state = $state WHERE id = $id;", cancellationToken,
            ("$headAfter", (object?)headAfter ?? DBNull.Value), ("$completedAt", DateTimeOffset.UtcNow.ToString("O")), ("$state", state), ("$id", recoveryPointId.ToString("D")));

    /// <inheritdoc />
    public Task LogOperationAsync(OperationLogEntry entry, CancellationToken cancellationToken) =>
        WriteAsync("""
            INSERT INTO operation_log(id, repository_id, operation_type, command_sanitized, outcome, exit_code, started_at, duration_ms, head_before, head_after)
            VALUES($id, $repositoryId, $operation, $command, $outcome, $exitCode, $startedAt, $duration, $headBefore, $headAfter);
            DELETE FROM operation_log WHERE id IN (
                SELECT id FROM operation_log WHERE repository_id = $repositoryId ORDER BY started_at DESC, id DESC LIMIT -1 OFFSET 500
            );
            """, cancellationToken,
            ("$id", entry.Id.ToString("D")), ("$repositoryId", entry.RepositoryId.Value.ToString("D")), ("$operation", entry.Operation.ToString()),
            ("$command", entry.CommandSanitized), ("$outcome", entry.Outcome), ("$exitCode", entry.ExitCode), ("$startedAt", entry.StartedAt.ToString("O")), ("$duration", entry.DurationMilliseconds),
            ("$headBefore", (object?)entry.HeadBefore ?? DBNull.Value), ("$headAfter", (object?)entry.HeadAfter ?? DBNull.Value));

    /// <inheritdoc />
    public async Task<IReadOnlyList<OperationLogEntry>> GetOperationLogAsync(RepositoryId repositoryId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, operation_type, command_sanitized, outcome, exit_code, started_at, duration_ms, head_before, head_after FROM operation_log WHERE repository_id = $repositoryId ORDER BY started_at DESC LIMIT 100;";
        command.Parameters.AddWithValue("$repositoryId", repositoryId.Value.ToString("D"));
        var entries = new List<OperationLogEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!Guid.TryParse(reader.GetString(0), out var id) || !Enum.TryParse<RepositoryOperationKind>(reader.GetString(1), out var operation) || !DateTimeOffset.TryParse(reader.GetString(5), out var startedAt)) continue;
            entries.Add(new OperationLogEntry(id, repositoryId, operation, reader.GetString(2), reader.GetString(3), reader.GetInt32(4), startedAt, reader.GetInt64(6), reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8)));
        }
        return entries;
    }

    /// <inheritdoc />
    public Task SaveGitIdentityAsync(GitIdentity identity, CancellationToken cancellationToken) =>
        WriteAsync("INSERT INTO git_identities(id, name, user_name, email, provider_host) VALUES($id, $name, $userName, $email, $providerHost) ON CONFLICT(id) DO UPDATE SET name = excluded.name, user_name = excluded.user_name, email = excluded.email, provider_host = excluded.provider_host;", cancellationToken,
            ("$id", identity.Id.ToString("D")), ("$name", identity.Name), ("$userName", identity.UserName), ("$email", identity.Email), ("$providerHost", (object?)identity.ProviderHost ?? DBNull.Value));

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitIdentity>> GetGitIdentitiesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, user_name, email, provider_host FROM git_identities ORDER BY name;";
        var identities = new List<GitIdentity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Guid.TryParse(reader.GetString(0), out var id)) identities.Add(new GitIdentity(id, reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4)));
        }
        return identities;
    }

    /// <inheritdoc />
    public Task SaveRepositoryIdentityRuleAsync(RepositoryIdentityRule rule, CancellationToken cancellationToken) =>
        WriteAsync("INSERT INTO repository_identity_rules(id, git_identity_id, host, owner, repository_name, local_path_prefix, priority) VALUES($id, $gitIdentityId, $host, $owner, $repositoryName, $localPathPrefix, $priority) ON CONFLICT(id) DO UPDATE SET git_identity_id = excluded.git_identity_id, host = excluded.host, owner = excluded.owner, repository_name = excluded.repository_name, local_path_prefix = excluded.local_path_prefix, priority = excluded.priority;", cancellationToken, ("$id", rule.Id.ToString("D")), ("$gitIdentityId", rule.GitIdentityId.ToString("D")), ("$host", (object?)rule.Host ?? DBNull.Value), ("$owner", (object?)rule.Owner ?? DBNull.Value), ("$repositoryName", (object?)rule.RepositoryName ?? DBNull.Value), ("$localPathPrefix", (object?)rule.LocalPathPrefix ?? DBNull.Value), ("$priority", rule.Priority));

    /// <inheritdoc />
    public Task DeleteRepositoryIdentityRuleAsync(Guid ruleId, CancellationToken cancellationToken) => WriteAsync("DELETE FROM repository_identity_rules WHERE id = $id;", cancellationToken, ("$id", ruleId.ToString("D")));

    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryIdentityRule>> GetRepositoryIdentityRulesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, git_identity_id, host, owner, repository_name, local_path_prefix, priority FROM repository_identity_rules ORDER BY priority DESC, id;";
        var rules = new List<RepositoryIdentityRule>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Guid.TryParse(reader.GetString(0), out var id) && Guid.TryParse(reader.GetString(1), out var identityId)) rules.Add(new RepositoryIdentityRule(id, identityId, reader.IsDBNull(2) ? null : reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetInt32(6)));
        }
        return rules;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<BranchPreset>> GetBranchPresetsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, prefix, display_name, is_enabled, is_builtin FROM branch_presets ORDER BY display_name;";
        var presets = new List<BranchPreset>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Guid.TryParse(reader.GetString(0), out var id)) presets.Add(new BranchPreset(id, reader.GetString(1), reader.GetString(2), reader.GetInt64(3) != 0, reader.GetInt64(4) != 0));
        }
        return presets;
    }

    /// <inheritdoc />
    public Task SaveBranchPresetAsync(BranchPreset preset, CancellationToken cancellationToken) =>
        WriteAsync("INSERT INTO branch_presets(id, prefix, display_name, is_enabled, is_builtin) VALUES($id, $prefix, $displayName, $enabled, $builtin) ON CONFLICT(id) DO UPDATE SET prefix = excluded.prefix, display_name = excluded.display_name, is_enabled = excluded.is_enabled, is_builtin = excluded.is_builtin;", cancellationToken, ("$id", preset.Id.ToString("D")), ("$prefix", preset.Prefix), ("$displayName", preset.DisplayName), ("$enabled", preset.IsEnabled ? 1 : 0), ("$builtin", preset.IsBuiltin ? 1 : 0));

    /// <inheritdoc />
    public Task DeleteBranchPresetAsync(Guid presetId, CancellationToken cancellationToken) => WriteAsync("DELETE FROM branch_presets WHERE id = $id;", cancellationToken, ("$id", presetId.ToString("D")));

    /// <inheritdoc />
    public Task SaveSshIdentityAsync(SshIdentity identity, CancellationToken cancellationToken) =>
        WriteAsync("INSERT INTO ssh_identities(id, git_identity_id, host, port, user_name, alias, private_key_path, public_key, fingerprint) VALUES($id, $gitIdentityId, $host, $port, $user, $alias, $privateKeyPath, $publicKey, $fingerprint) ON CONFLICT(id) DO UPDATE SET host = excluded.host, port = excluded.port, user_name = excluded.user_name, alias = excluded.alias, private_key_path = excluded.private_key_path, public_key = excluded.public_key, fingerprint = excluded.fingerprint;", cancellationToken,
            ("$id", identity.Id.ToString("D")), ("$gitIdentityId", identity.GitIdentityId.ToString("D")), ("$host", identity.Host), ("$port", identity.Port), ("$user", identity.User), ("$alias", identity.Alias), ("$privateKeyPath", identity.PrivateKeyPath), ("$publicKey", identity.PublicKey), ("$fingerprint", identity.Fingerprint));

    /// <inheritdoc />
    public Task DeleteSshIdentityAsync(Guid identityId, CancellationToken cancellationToken) => WriteAsync("DELETE FROM ssh_identities WHERE id = $id;", cancellationToken, ("$id", identityId.ToString("D")));

    /// <inheritdoc />
    public async Task<IReadOnlyList<SshIdentity>> GetSshIdentitiesAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, git_identity_id, host, port, user_name, alias, private_key_path, public_key, fingerprint FROM ssh_identities ORDER BY alias;";
        var identities = new List<SshIdentity>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Guid.TryParse(reader.GetString(0), out var id) && Guid.TryParse(reader.GetString(1), out var gitIdentityId)) identities.Add(new SshIdentity(id, gitIdentityId, reader.GetString(2), reader.GetInt32(3), reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetString(7), reader.GetString(8)));
        }
        return identities;
    }

    /// <inheritdoc />
    public async Task SaveCommitPageAsync(RepositoryId repositoryId, string revision, int skip, IReadOnlyList<Commit> commits, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await ExecuteInTransactionAsync(connection, transaction, "DELETE FROM cached_commit_pages WHERE repository_id = $repositoryId AND revision = $revision AND page_skip = $skip;", cancellationToken, ("$repositoryId", repositoryId.Value.ToString("D")), ("$revision", revision), ("$skip", skip)).ConfigureAwait(false);
            await ExecuteInTransactionAsync(connection, transaction, "DELETE FROM cached_commit_page_metadata WHERE repository_id = $repositoryId AND revision = $revision AND page_skip = $skip;", cancellationToken, ("$repositoryId", repositoryId.Value.ToString("D")), ("$revision", revision), ("$skip", skip)).ConfigureAwait(false);
            for (var index = 0; index < commits.Count; index++)
            {
                var commit = commits[index];
                await ExecuteInTransactionAsync(connection, transaction, "INSERT INTO cached_commits(repository_id, hash, tree_hash, subject, body, author_name, author_email, authored_at, parents, refs) VALUES($repositoryId, $hash, $treeHash, $subject, $body, $authorName, $authorEmail, $authoredAt, $parents, $refs) ON CONFLICT(repository_id, hash) DO UPDATE SET refs = excluded.refs; INSERT INTO cached_commit_pages(repository_id, revision, page_skip, ordinal, hash) VALUES($repositoryId, $revision, $skip, $ordinal, $hash);", cancellationToken, ("$repositoryId", repositoryId.Value.ToString("D")), ("$hash", commit.Hash), ("$treeHash", commit.TreeHash), ("$subject", commit.Subject), ("$body", commit.Body), ("$authorName", commit.AuthorName), ("$authorEmail", commit.AuthorEmail), ("$authoredAt", commit.AuthoredAt.ToString("O")), ("$parents", string.Join('\0', commit.Parents)), ("$refs", string.Join('\0', commit.Refs)), ("$revision", revision), ("$skip", skip), ("$ordinal", index)).ConfigureAwait(false);
            }
            var estimatedSize = commits.Sum(EstimateCommitBytes);
            await ExecuteInTransactionAsync(connection, transaction, "INSERT INTO cached_commit_page_metadata(repository_id, revision, page_skip, size_bytes, accessed_at) VALUES($repositoryId, $revision, $skip, $sizeBytes, $accessedAt);", cancellationToken, ("$repositoryId", repositoryId.Value.ToString("D")), ("$revision", revision), ("$skip", skip), ("$sizeBytes", estimatedSize), ("$accessedAt", DateTimeOffset.UtcNow.ToString("O"))).ConfigureAwait(false);
            transaction.Commit();
        }
        finally { _writeGate.Release(); }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Commit>> GetCachedCommitPageAsync(RepositoryId repositoryId, string revision, int skip, int take, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT c.hash, c.tree_hash, c.subject, c.body, c.author_name, c.author_email, c.authored_at, c.parents, c.refs FROM cached_commit_pages p JOIN cached_commits c ON c.repository_id = p.repository_id AND c.hash = p.hash WHERE p.repository_id = $repositoryId AND p.revision = $revision AND p.page_skip = $skip ORDER BY p.ordinal LIMIT $take;";
        command.Parameters.AddWithValue("$repositoryId", repositoryId.Value.ToString("D")); command.Parameters.AddWithValue("$revision", revision); command.Parameters.AddWithValue("$skip", skip); command.Parameters.AddWithValue("$take", take);
        var commits = new List<Commit>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) if (DateTimeOffset.TryParse(reader.GetString(6), out var authoredAt)) commits.Add(new Commit(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5), authoredAt, reader.GetString(7).Split('\0', StringSplitOptions.RemoveEmptyEntries), reader.GetString(8).Split('\0', StringSplitOptions.RemoveEmptyEntries)));
        }
        if (commits.Count > 0)
        {
            await TouchCommitPageAsync(repositoryId, revision, skip, cancellationToken).ConfigureAwait(false);
        }

        return commits;
    }

    /// <inheritdoc />
    public async Task<CommitCacheUsage> GetCommitCacheUsageAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(size_bytes), 0), COUNT(*) FROM cached_commit_page_metadata;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new CommitCacheUsage(reader.GetInt64(0), reader.GetInt32(1), DateTimeOffset.UtcNow)
            : new CommitCacheUsage(0, 0, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public async Task<CommitCacheUsage> TrimCommitCacheAsync(long maximumBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            while (await GetCommitCacheBytesAsync(connection, transaction, cancellationToken).ConfigureAwait(false) > maximumBytes)
            {
                var candidate = await GetOldestCommitPageAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
                if (candidate is null) break;
                await ExecuteInTransactionAsync(connection, transaction, "DELETE FROM cached_commit_pages WHERE repository_id = $repositoryId AND revision = $revision AND page_skip = $skip; DELETE FROM cached_commit_page_metadata WHERE repository_id = $repositoryId AND revision = $revision AND page_skip = $skip;", cancellationToken, ("$repositoryId", candidate.Value.RepositoryId), ("$revision", candidate.Value.Revision), ("$skip", candidate.Value.Skip)).ConfigureAwait(false);
            }
            await ExecuteInTransactionAsync(connection, transaction, "DELETE FROM cached_commits WHERE NOT EXISTS (SELECT 1 FROM cached_commit_pages p WHERE p.repository_id = cached_commits.repository_id AND p.hash = cached_commits.hash);", cancellationToken).ConfigureAwait(false);
            transaction.Commit();
        }
        finally
        {
            _writeGate.Release();
        }

        return await GetCommitCacheUsageAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DiffChunk>> GetDiffChunksAsync(DiffCacheKey key, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ordinal, start_line, payload_json FROM diff_chunks WHERE repository_id = $repositoryId AND path = $path AND staged = $staged AND state_token = $stateToken AND format_version = $formatVersion ORDER BY ordinal;";
        command.Parameters.AddWithValue("$repositoryId", key.RepositoryId.Value.ToString("D"));
        command.Parameters.AddWithValue("$path", key.Path);
        command.Parameters.AddWithValue("$staged", key.Staged ? 1 : 0);
        command.Parameters.AddWithValue("$stateToken", key.StateToken);
        command.Parameters.AddWithValue("$formatVersion", key.FormatVersion);
        var chunks = new List<DiffChunk>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var lines = JsonSerializer.Deserialize(reader.GetString(2), StorageJsonContext.Default.DiffLineArray) as DiffLine[];
            if (lines is not null) chunks.Add(new DiffChunk(reader.GetInt32(0), reader.GetInt32(1), lines));
        }
        if (chunks.Count > 0)
        {
            await using var touch = connection.CreateCommand();
            touch.CommandText = "UPDATE diff_chunks SET accessed_at = $now WHERE repository_id = $repositoryId AND path = $path AND staged = $staged AND state_token = $stateToken AND format_version = $formatVersion;";
            touch.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            touch.Parameters.AddWithValue("$repositoryId", key.RepositoryId.Value.ToString("D")); touch.Parameters.AddWithValue("$path", key.Path); touch.Parameters.AddWithValue("$staged", key.Staged ? 1 : 0); touch.Parameters.AddWithValue("$stateToken", key.StateToken); touch.Parameters.AddWithValue("$formatVersion", key.FormatVersion);
            await touch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        return chunks;
    }

    /// <inheritdoc />
    public async Task SaveDiffChunksAsync(DiffCacheKey key, IReadOnlyList<DiffChunk> chunks, CancellationToken cancellationToken)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            using var transaction = connection.BeginTransaction();
            await ExecuteInTransactionAsync(connection, transaction, "DELETE FROM diff_chunks WHERE repository_id = $repositoryId AND path = $path AND staged = $staged AND state_token = $stateToken AND format_version = $formatVersion;", cancellationToken, ("$repositoryId", key.RepositoryId.Value.ToString("D")), ("$path", key.Path), ("$staged", key.Staged ? 1 : 0), ("$stateToken", key.StateToken), ("$formatVersion", key.FormatVersion)).ConfigureAwait(false);
            foreach (var chunk in chunks)
            {
                var payload = JsonSerializer.Serialize(chunk.Lines.ToArray(), StorageJsonContext.Default.DiffLineArray);
                await ExecuteInTransactionAsync(connection, transaction, "INSERT INTO diff_chunks(repository_id, path, staged, state_token, format_version, ordinal, start_line, payload_json, size_bytes, accessed_at) VALUES($repositoryId, $path, $staged, $stateToken, $formatVersion, $ordinal, $startLine, $payload, $sizeBytes, $accessedAt);", cancellationToken, ("$repositoryId", key.RepositoryId.Value.ToString("D")), ("$path", key.Path), ("$staged", key.Staged ? 1 : 0), ("$stateToken", key.StateToken), ("$formatVersion", key.FormatVersion), ("$ordinal", chunk.Ordinal), ("$startLine", chunk.StartLine), ("$payload", payload), ("$sizeBytes", System.Text.Encoding.UTF8.GetByteCount(payload)), ("$accessedAt", DateTimeOffset.UtcNow.ToString("O"))).ConfigureAwait(false);
            }
            transaction.Commit();
        }
        finally { _writeGate.Release(); }
    }

    /// <inheritdoc />
    public async Task<DiffCacheUsage> GetDiffCacheUsageAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(size_bytes), 0), COUNT(*) FROM diff_chunks;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? new DiffCacheUsage(reader.GetInt64(0), reader.GetInt32(1), DateTimeOffset.UtcNow) : new DiffCacheUsage(0, 0, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public async Task<DiffCacheUsage> TrimDiffCacheAsync(long maximumBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM diff_chunks WHERE rowid IN (SELECT rowid FROM diff_chunks WHERE (SELECT COALESCE(SUM(size_bytes), 0) FROM diff_chunks) - (SELECT COALESCE(SUM(size_bytes), 0) FROM diff_chunks AS newer WHERE newer.accessed_at > diff_chunks.accessed_at) > $maximumBytes);";
            command.Parameters.AddWithValue("$maximumBytes", maximumBytes);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
        return await GetDiffCacheUsageAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<BranchComparison?> GetCachedBranchComparisonAsync(RepositoryId repositoryId, string baseTip, string sourceTip, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT payload_json FROM cached_branch_comparisons WHERE repository_id = $repositoryId AND base_tip = $baseTip AND source_tip = $sourceTip;";
        command.Parameters.AddWithValue("$repositoryId", repositoryId.Value.ToString("D"));
        command.Parameters.AddWithValue("$baseTip", baseTip);
        command.Parameters.AddWithValue("$sourceTip", sourceTip);
        var payload = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        if (string.IsNullOrEmpty(payload)) return null;
        BranchComparison? comparison;
        try
        {
            comparison = JsonSerializer.Deserialize(payload, StorageJsonContext.Default.BranchComparison);
        }
        catch (JsonException)
        {
            return null;
        }

        if (comparison is not null)
        {
            await WriteAsync("UPDATE cached_branch_comparisons SET accessed_at = $accessedAt WHERE repository_id = $repositoryId AND base_tip = $baseTip AND source_tip = $sourceTip;", cancellationToken, ("$accessedAt", DateTimeOffset.UtcNow.ToString("O")), ("$repositoryId", repositoryId.Value.ToString("D")), ("$baseTip", baseTip), ("$sourceTip", sourceTip)).ConfigureAwait(false);
        }
        return comparison;
    }

    /// <inheritdoc />
    public async Task SaveBranchComparisonAsync(RepositoryId repositoryId, string baseTip, string sourceTip, BranchComparison comparison, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        var payload = JsonSerializer.Serialize(comparison, StorageJsonContext.Default.BranchComparison);
        await WriteAsync("INSERT INTO cached_branch_comparisons(repository_id, base_tip, source_tip, payload_json, size_bytes, accessed_at) VALUES($repositoryId, $baseTip, $sourceTip, $payload, $sizeBytes, $accessedAt) ON CONFLICT(repository_id, base_tip, source_tip) DO UPDATE SET payload_json = excluded.payload_json, size_bytes = excluded.size_bytes, accessed_at = excluded.accessed_at;", cancellationToken, ("$repositoryId", repositoryId.Value.ToString("D")), ("$baseTip", baseTip), ("$sourceTip", sourceTip), ("$payload", payload), ("$sizeBytes", System.Text.Encoding.UTF8.GetByteCount(payload)), ("$accessedAt", DateTimeOffset.UtcNow.ToString("O"))).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<BranchComparisonCacheUsage> GetBranchComparisonCacheUsageAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(size_bytes), 0), COUNT(*) FROM cached_branch_comparisons;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new BranchComparisonCacheUsage(reader.GetInt64(0), reader.GetInt32(1), DateTimeOffset.UtcNow)
            : new BranchComparisonCacheUsage(0, 0, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public async Task TrimBranchComparisonCacheAsync(long maximumBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM cached_branch_comparisons WHERE rowid IN (SELECT rowid FROM cached_branch_comparisons WHERE (SELECT COALESCE(SUM(size_bytes), 0) FROM cached_branch_comparisons) - (SELECT COALESCE(SUM(size_bytes), 0) FROM cached_branch_comparisons AS newer WHERE newer.accessed_at > cached_branch_comparisons.accessed_at) > $maximumBytes);";
            command.Parameters.AddWithValue("$maximumBytes", maximumBytes);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    /// <inheritdoc />
    public async Task<MemoryMode> GetMemoryModeAsync(CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value_json FROM app_settings WHERE key = 'memory_mode';";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        return Enum.TryParse<MemoryMode>(value, out var mode) ? mode : MemoryMode.Automatic;
    }

    /// <inheritdoc />
    public Task SaveMemoryModeAsync(MemoryMode mode, CancellationToken cancellationToken) =>
        WriteAsync("INSERT INTO app_settings(key, value_json, updated_at) VALUES('memory_mode', $value, $updatedAt) ON CONFLICT(key) DO UPDATE SET value_json = excluded.value_json, updated_at = excluded.updated_at;", cancellationToken, ("$value", mode.ToString()), ("$updatedAt", DateTimeOffset.UtcNow.ToString("O")));

    private async Task TouchCommitPageAsync(RepositoryId repositoryId, string revision, int skip, CancellationToken cancellationToken) =>
        await WriteAsync("UPDATE cached_commit_page_metadata SET accessed_at = $accessedAt WHERE repository_id = $repositoryId AND revision = $revision AND page_skip = $skip;", cancellationToken, ("$accessedAt", DateTimeOffset.UtcNow.ToString("O")), ("$repositoryId", repositoryId.Value.ToString("D")), ("$revision", revision), ("$skip", skip)).ConfigureAwait(false);

    private static async Task<long> GetCommitCacheBytesAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(SUM(size_bytes), 0) FROM cached_commit_page_metadata;";
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<(string RepositoryId, string Revision, int Skip)?> GetOldestCommitPageAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT repository_id, revision, page_skip FROM cached_commit_page_metadata ORDER BY accessed_at, repository_id, revision, page_skip LIMIT 1;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? (reader.GetString(0), reader.GetString(1), reader.GetInt32(2)) : null;
    }

    private static int EstimateCommitBytes(Commit commit) => Math.Max(128,
        (commit.Hash.Length + commit.TreeHash.Length + commit.Subject.Length + commit.Body.Length + commit.AuthorName.Length + commit.AuthorEmail.Length +
        commit.Parents.Sum(static parent => parent.Length) + commit.Refs.Sum(static reference => reference.Length)) * sizeof(char));

    private async Task WriteAsync(string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync(connection, sql, cancellationToken, parameters).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureColumnAsync(SqliteConnection connection, string tableName, string columnName, string definition, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({tableName});";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var found = false;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.Ordinal)) { found = true; break; }
        }
        await reader.DisposeAsync().ConfigureAwait(false);
        if (!found)
        {
            await ExecuteAsync(connection, $"ALTER TABLE {tableName} ADD COLUMN {columnName} {definition};", cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ExecuteInTransactionAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _writeGate.Dispose();
    }
}
