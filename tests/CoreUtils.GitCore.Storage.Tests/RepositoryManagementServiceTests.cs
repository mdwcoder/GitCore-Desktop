using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.Storage.Tests;

/// <summary>Verifies registration removal and physically destructive deletion stay separate.</summary>
public sealed class RepositoryManagementServiceTests
{
    [Fact]
    public async Task RemovesRegistrationWithoutTouchingFilesThenDeletesOnlyAfterExactConfirmation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-repository-management-" + Guid.NewGuid().ToString("N"));
        var databaseDirectory = Path.Combine(Path.GetTempPath(), "gitcore-repository-management-db-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "tracked.txt"), "content", cancellationToken);
            var store = new SqliteRepositoryStore(Path.Combine(databaseDirectory, "cache.db"));
            await store.InitializeAsync(cancellationToken);
            var repository = new Repository(RepositoryId.New(), directory, Path.Combine(directory, ".git"), Path.Combine(directory, ".git"), "managed", true, DateTimeOffset.UtcNow);
            await store.UpsertRepositoryAsync(repository, cancellationToken);
            var service = new RepositoryManagementService(store);

            var removed = await service.RemoveFromApplicationAsync(repository, cancellationToken);

            Assert.True(removed.IsSuccess);
            Assert.True(Directory.Exists(directory));
            Assert.Empty(await store.GetRecentRepositoriesAsync(cancellationToken));

            await store.UpsertRepositoryAsync(repository, cancellationToken);
            var rejected = await service.DeleteRepositoryFilesAsync(repository, "not the repository path", cancellationToken);
            Assert.False(rejected.IsSuccess);
            Assert.True(Directory.Exists(directory));

            var deleted = await service.DeleteRepositoryFilesAsync(repository, directory, cancellationToken);
            Assert.True(deleted.IsSuccess, deleted.Failure?.Detail);
            Assert.False(Directory.Exists(directory));
            Assert.Empty(await store.GetRecentRepositoriesAsync(cancellationToken));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            if (Directory.Exists(databaseDirectory)) Directory.Delete(databaseDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task RefusesDeletionWhenRepositoryTreeContainsSymbolicLink()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-repository-link-" + Guid.NewGuid().ToString("N"));
        var databaseDirectory = Path.Combine(Path.GetTempPath(), "gitcore-repository-link-db-" + Guid.NewGuid().ToString("N"));
        var target = Path.Combine(Path.GetTempPath(), "gitcore-repository-link-target-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            Directory.CreateDirectory(target);
            try { Directory.CreateSymbolicLink(Path.Combine(directory, "linked-directory"), target); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }
            var store = new SqliteRepositoryStore(Path.Combine(databaseDirectory, "cache.db"));
            await store.InitializeAsync(cancellationToken);
            var repository = new Repository(RepositoryId.New(), directory, Path.Combine(directory, ".git"), Path.Combine(directory, ".git"), "linked", true, DateTimeOffset.UtcNow);
            await store.UpsertRepositoryAsync(repository, cancellationToken);

            var deleted = await new RepositoryManagementService(store).DeleteRepositoryFilesAsync(repository, directory, cancellationToken);

            Assert.False(deleted.IsSuccess);
            Assert.Equal(GitFailureCategory.RepositoryUnsafe, deleted.Failure?.Category);
            Assert.True(Directory.Exists(directory));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            if (Directory.Exists(databaseDirectory)) Directory.Delete(databaseDirectory, recursive: true);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        }
    }
}
