using System.Security.Cryptography;
using System.Text;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Stores parsed working-tree diffs as independently evictable SQLite fragments.</summary>
public sealed class CachedDiffService : IDiffService
{
    private const int FormatVersion = 1;
    private const int RowsPerChunk = 500;
    private readonly IDiffService _inner;
    private readonly IRepositoryStore _store;

    /// <summary>Creates a cache decorator around the Git CLI diff reader.</summary>
    public CachedDiffService(IDiffService inner, IRepositoryStore store) { _inner = inner; _store = store; }

    /// <inheritdoc />
    public async Task<OperationResult<DiffContent>> GetWorkingTreeDiffAsync(Repository repository, string path, bool staged, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(static part => part is "." or ".."))
        {
            return OperationResult<DiffContent>.Fail(new GitFailure(GitFailureCategory.Validation, "The diff path must be a repository-relative path."));
        }
        var key = new DiffCacheKey(repository.Id, path, staged, await CreateStateTokenAsync(repository, path, staged, cancellationToken).ConfigureAwait(false), FormatVersion);
        var cached = await _store.GetDiffChunksAsync(key, cancellationToken).ConfigureAwait(false);
        if (cached.Count > 0)
        {
            return OperationResult<DiffContent>.Success(new DiffContent(path, false, false, cached.OrderBy(static chunk => chunk.Ordinal).SelectMany(static chunk => chunk.Lines).ToArray()));
        }

        var loaded = await _inner.GetWorkingTreeDiffAsync(repository, path, staged, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess || loaded.Value is null) return loaded;
        if (!loaded.Value.IsBinary && !loaded.Value.IsTruncated)
        {
            var chunks = loaded.Value.Lines.Chunk(RowsPerChunk).Select((lines, ordinal) => new DiffChunk(ordinal, ordinal * RowsPerChunk, lines)).ToArray();
            if (chunks.Length > 0) await _store.SaveDiffChunksAsync(key, chunks, cancellationToken).ConfigureAwait(false);
        }
        return loaded;
    }

    private static async Task<string> CreateStateTokenAsync(Repository repository, string path, bool staged, CancellationToken cancellationToken)
    {
        var content = new StringBuilder().Append("v1|").Append(staged).Append('|').Append(path).Append('|');
        AppendFileToken(content, Path.Combine(repository.GitDirectory, "HEAD"));
        AppendFileToken(content, Path.Combine(repository.GitDirectory, "index"));
        if (!staged) await AppendContentTokenAsync(content, Path.Combine(repository.Path, path), cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content.ToString())));
    }

    private static void AppendFileToken(StringBuilder content, string path)
    {
        var info = new FileInfo(path);
        content.Append(info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "missing").Append('|');
    }

    private static async Task AppendContentTokenAsync(StringBuilder content, string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        if (!info.Exists) { content.Append("missing"); return; }
        const int sampleSize = 4096;
        var buffer = new byte[Math.Min(sampleSize, (int)Math.Min(info.Length, sampleSize))];
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: sampleSize, useAsync: true);
        var first = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        content.Append(info.Length).Append(':').Append(info.LastWriteTimeUtc.Ticks).Append(':').Append(Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, first))));
        if (info.Length > sampleSize)
        {
            stream.Seek(-sampleSize, SeekOrigin.End);
            var last = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            content.Append(':').Append(Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, last))));
        }
    }
}
