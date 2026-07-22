using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.Storage.Tests;

/// <summary>Proves working-tree diff fragments are reused without retaining a full document in memory.</summary>
public sealed class CachedDiffServiceTests
{
    [Fact]
    public async Task ReusesChunkedDiffFromSqliteForUnchangedFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-diff-cache-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            var repository = new Repository(RepositoryId.New(), directory, Path.Combine(directory, ".git"), Path.Combine(directory, ".git"), "repo", true, DateTimeOffset.UtcNow);
            Directory.CreateDirectory(repository.GitDirectory);
            await File.WriteAllTextAsync(Path.Combine(repository.GitDirectory, "HEAD"), "ref: refs/heads/main\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(repository.GitDirectory, "index"), "index", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(directory, "sample.txt"), "sample", cancellationToken);
            var store = new SqliteRepositoryStore(Path.Combine(directory, "cache.db"));
            await store.InitializeAsync(cancellationToken);
            await store.UpsertRepositoryAsync(repository, cancellationToken);
            var source = new CountingDiffService();
            var service = new CachedDiffService(source, store);

            var first = await service.GetWorkingTreeDiffAsync(repository, "sample.txt", false, cancellationToken);
            var second = await service.GetWorkingTreeDiffAsync(repository, "sample.txt", false, cancellationToken);

            Assert.True(first.IsSuccess);
            Assert.True(second.IsSuccess);
            Assert.Equal(1, source.CallCount);
            Assert.Equal(first.Value!.Lines, second.Value!.Lines);
            Assert.Equal(1, (await store.GetDiffCacheUsageAsync(cancellationToken)).Chunks);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class CountingDiffService : IDiffService
    {
        public int CallCount { get; private set; }
        public Task<OperationResult<DiffContent>> GetWorkingTreeDiffAsync(Repository repository, string path, bool staged, CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(OperationResult<DiffContent>.Success(new DiffContent(path, false, false, [new DiffLine(1, 1, "unchanged", DiffLineKind.Context), new DiffLine(null, 2, "added", DiffLineKind.Added)])));
        }
    }
}
