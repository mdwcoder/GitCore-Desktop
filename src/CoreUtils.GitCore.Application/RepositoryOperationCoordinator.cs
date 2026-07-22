using System.Collections.Concurrent;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Application;

/// <summary>Serializes all reads and writes per repository while allowing independent repositories to progress.</summary>
public sealed class RepositoryOperationCoordinator : IRepositoryOperationCoordinator
{
    private readonly ConcurrentDictionary<RepositoryId, SemaphoreSlim> _locks = new();

    /// <inheritdoc />
    public Task<T> ReadAsync<T>(RepositoryId repositoryId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        ExecuteAsync(repositoryId, action, cancellationToken);

    /// <inheritdoc />
    public Task<T> WriteAsync<T>(RepositoryId repositoryId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) =>
        ExecuteAsync(repositoryId, action, cancellationToken);

    private async Task<T> ExecuteAsync<T>(RepositoryId repositoryId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
    {
        var gate = _locks.GetOrAdd(repositoryId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }
}
