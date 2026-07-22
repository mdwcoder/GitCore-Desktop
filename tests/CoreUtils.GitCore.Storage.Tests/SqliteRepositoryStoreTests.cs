using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;
using Microsoft.Data.Sqlite;

namespace CoreUtils.GitCore.Storage.Tests;

/// <summary>Storage migration and roundtrip tests.</summary>
public sealed class SqliteRepositoryStoreTests
{
    [Fact]
    public async Task PhysicallyRotatesOperationLogToFiveHundredEntriesPerRepository()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-log-rotation", Guid.NewGuid().ToString("N"));
        var database = Path.Combine(directory, "cache.db");
        try
        {
            using var store = new SqliteRepositoryStore(database);
            await store.InitializeAsync(CancellationToken.None);
            var repository = new Repository(RepositoryId.New(), Path.Combine(directory, "repository"), Path.Combine(directory, "repository", ".git"), Path.Combine(directory, "repository", ".git"), "rotation", true, DateTimeOffset.UtcNow);
            await store.UpsertRepositoryAsync(repository, CancellationToken.None);
            var startedAt = DateTimeOffset.UtcNow;
            for (var index = 0; index < 501; index++)
            {
                await store.LogOperationAsync(new OperationLogEntry(Guid.NewGuid(), repository.Id, RepositoryOperationKind.Fetch, "git fetch", "Succeeded", 0, startedAt.AddSeconds(index), 1, null, null), CancellationToken.None);
            }

            await using var connection = new SqliteConnection($"Data Source={database}");
            await connection.OpenAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM operation_log WHERE repository_id = $repositoryId;";
            command.Parameters.AddWithValue("$repositoryId", repository.Id.Value.ToString("D"));
            Assert.Equal(500L, await command.ExecuteScalarAsync(CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task PersistsCustomBranchPresetsAndBuiltinActivation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SqliteRepositoryStore(Path.Combine(directory, "cache.db"));
            await store.InitializeAsync(CancellationToken.None);
            var service = new BranchPresetService(store);

            var initial = await service.GetAllAsync(CancellationToken.None);
            var feature = Assert.Single(initial, item => item.Prefix == "feature");
            Assert.Equal(10, initial.Count);
            Assert.True(feature.IsBuiltin);

            await service.SetEnabledAsync(feature, false, CancellationToken.None);
            var added = await service.AddCustomAsync("maintenance/", CancellationToken.None);
            Assert.True(added.IsSuccess);
            var duplicate = await service.AddCustomAsync("MAINTENANCE", CancellationToken.None);
            Assert.False(duplicate.IsSuccess);

            var saved = await service.GetAllAsync(CancellationToken.None);
            Assert.False(Assert.Single(saved, item => item.Prefix == "feature").IsEnabled);
            var custom = Assert.Single(saved, item => item.Prefix == "maintenance");
            Assert.False(custom.IsBuiltin);
            Assert.False((await service.DeleteCustomAsync(feature, CancellationToken.None)).IsSuccess);
            Assert.True((await service.DeleteCustomAsync(custom, CancellationToken.None)).IsSuccess);
            Assert.DoesNotContain((await service.GetAllAsync(CancellationToken.None)), item => item.Prefix == "maintenance");
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task InitializesAndReturnsSavedRepository()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-tests", Guid.NewGuid().ToString("N"));
        var database = Path.Combine(directory, "cache.db");
        try
        {
            var store = new SqliteRepositoryStore(database);
            await store.InitializeAsync(CancellationToken.None);
            var repository = new Repository(RepositoryId.New(), "/tmp/repo", "/tmp/repo/.git", "/tmp/repo/.git", "repo", false, DateTimeOffset.UtcNow);

            await store.UpsertRepositoryAsync(repository, CancellationToken.None);
            var recent = await store.GetRecentRepositoriesAsync(CancellationToken.None);

            var saved = Assert.Single(recent);
            Assert.Equal(repository.Path, saved.Path);

            var identity = new GitIdentity(Guid.NewGuid(), "Work", "GitCore", "gitcore@example.invalid", "github.com");
            var sshIdentity = new SshIdentity(Guid.NewGuid(), identity.Id, "github.com", 22, "git", "gitcore-work", "/tmp/id_ed25519", "ssh-ed25519 AAAA", "SHA256:test");
            await store.SaveGitIdentityAsync(identity, CancellationToken.None);
            await store.SaveSshIdentityAsync(sshIdentity, CancellationToken.None);

            Assert.Equal(identity, Assert.Single(await store.GetGitIdentitiesAsync(CancellationToken.None)));
            Assert.Equal(sshIdentity, Assert.Single(await store.GetSshIdentitiesAsync(CancellationToken.None)));

            var identityRule = new RepositoryIdentityRule(Guid.NewGuid(), identity.Id, "github.com", "coreutils", "gitcore-desktop", null, 5);
            await store.SaveRepositoryIdentityRuleAsync(identityRule, CancellationToken.None);
            Assert.Equal(identityRule, Assert.Single(await store.GetRepositoryIdentityRulesAsync(CancellationToken.None)));
            await store.DeleteRepositoryIdentityRuleAsync(identityRule.Id, CancellationToken.None);
            Assert.Empty(await store.GetRepositoryIdentityRulesAsync(CancellationToken.None));

            var commit = new Commit("abc", "tree", "subject", "body", "Author", "author@example.invalid", DateTimeOffset.UtcNow, ["parent"], ["HEAD"]);
            await store.SaveCommitPageAsync(repository.Id, "HEAD", 0, [commit], CancellationToken.None);
            var cachedCommit = Assert.Single(await store.GetCachedCommitPageAsync(repository.Id, "HEAD", 0, 50, CancellationToken.None));
            Assert.Equal(commit.Hash, cachedCommit.Hash);
            Assert.Equal(commit.Subject, cachedCommit.Subject);
            Assert.Equal(commit.Parents, cachedCommit.Parents);
            Assert.Equal(commit.Refs, cachedCommit.Refs);

            var secondCommit = commit with { Hash = "def", Subject = new string('x', 600) };
            await store.SaveCommitPageAsync(repository.Id, "HEAD", 50, [secondCommit], CancellationToken.None);
            var usage = await store.GetCommitCacheUsageAsync(CancellationToken.None);
            Assert.Equal(2, usage.Pages);
            Assert.True(usage.Bytes > 0);
            var trimmed = await store.TrimCommitCacheAsync(0, CancellationToken.None);
            Assert.Equal(0, trimmed.Pages);
            Assert.Empty(await store.GetCachedCommitPageAsync(repository.Id, "HEAD", 0, 50, CancellationToken.None));

            var diffKey = new DiffCacheKey(repository.Id, "src/Program.cs", false, "working-tree-state", 1);
            var diffChunk = new DiffChunk(0, 0, [new DiffLine(1, 1, "using CoreUtils;", DiffLineKind.Context), new DiffLine(null, 2, "new line", DiffLineKind.Added)]);
            await store.SaveDiffChunksAsync(diffKey, [diffChunk], CancellationToken.None);
            var cachedDiff = Assert.Single(await store.GetDiffChunksAsync(diffKey, CancellationToken.None));
            Assert.Equal(diffChunk.Lines, cachedDiff.Lines);
            var diffUsage = await store.GetDiffCacheUsageAsync(CancellationToken.None);
            Assert.Equal(1, diffUsage.Chunks);
            Assert.True(diffUsage.Bytes > 0);
            var trimmedDiff = await store.TrimDiffCacheAsync(0, CancellationToken.None);
            Assert.Equal(0, trimmedDiff.Chunks);

            var comparison = new BranchComparison("main", "feature/cache", "merge-base", 0, 1,
                [], [new ComparisonCommit("comparison", "cached comparison", "Author", "author@example.invalid", DateTimeOffset.UtcNow)],
                [new ComparisonFileStat("renamed.txt", 1, 0, false, "before.txt")], false, false);
            await store.SaveBranchComparisonAsync(repository.Id, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", comparison, CancellationToken.None);
            var cachedComparison = await store.GetCachedBranchComparisonAsync(repository.Id, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", CancellationToken.None);
            Assert.NotNull(cachedComparison);
            Assert.Equal("before.txt", Assert.Single(cachedComparison!.Files).PreviousPath);
            var comparisonUsage = await store.GetBranchComparisonCacheUsageAsync(CancellationToken.None);
            Assert.Equal(1, comparisonUsage.Entries);
            Assert.True(comparisonUsage.Bytes > 0);
            await store.TrimBranchComparisonCacheAsync(0, CancellationToken.None);
            Assert.Null(await store.GetCachedBranchComparisonAsync(repository.Id, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task TenThousandCachedCommitsRemainPagedAndCanBeTrimmed()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-performance", Guid.NewGuid().ToString("N"));
        try
        {
            using var store = new SqliteRepositoryStore(Path.Combine(directory, "cache.db"));
            await store.InitializeAsync(CancellationToken.None);
            var repository = new Repository(RepositoryId.New(), Path.Combine(directory, "repository"), Path.Combine(directory, "repository", ".git"), Path.Combine(directory, "repository", ".git"), "performance", true, DateTimeOffset.UtcNow);
            await store.UpsertRepositoryAsync(repository, CancellationToken.None);
            var timestamp = DateTimeOffset.UtcNow;

            for (var page = 0; page < 100; page++)
            {
                var commits = new List<Commit>(100);
                for (var item = 0; item < 100; item++)
                {
                    var ordinal = (page * 100) + item;
                    commits.Add(new Commit(ordinal.ToString("x40", System.Globalization.CultureInfo.InvariantCulture), "tree", "Commit " + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture), "bounded projection", "Author", "author@example.invalid", timestamp, [], []));
                }
                await store.SaveCommitPageAsync(repository.Id, "main", page * 100, commits, CancellationToken.None);
            }

            var requestedPage = await store.GetCachedCommitPageAsync(repository.Id, "main", 5_000, 100, CancellationToken.None);
            var beforeTrim = await store.GetCommitCacheUsageAsync(CancellationToken.None);
            Assert.Equal(100, requestedPage.Count);
            Assert.Equal("Commit 5000", requestedPage[0].Subject);
            Assert.Equal(100, beforeTrim.Pages);
            Assert.True(beforeTrim.Bytes > 500_000);

            var afterTrim = await store.TrimCommitCacheAsync(100_000, CancellationToken.None);
            Assert.True(afterTrim.Bytes <= 100_000);
            Assert.True(afterTrim.Pages < beforeTrim.Pages);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
