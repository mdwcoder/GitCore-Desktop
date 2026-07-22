using System.Security.Cryptography;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Downloads a bounded HTTPS installer into application-owned temporary storage and verifies its SHA-256.</summary>
public sealed class VerifiedInstallerDownloader
{
    private const long MaximumInstallerBytes = 512L * 1024L * 1024L;
    private readonly HttpClient _httpClient;
    private readonly string _downloadDirectory;

    /// <summary>Creates a downloader with an application-owned temporary directory.</summary>
    public VerifiedInstallerDownloader(HttpClient? httpClient = null, string? downloadDirectory = null)
    {
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _downloadDirectory = downloadDirectory ?? Path.Combine(AppPaths.DataDirectory, "downloads");
    }

    /// <summary>Downloads the supplied HTTPS source only when the expected SHA-256 is valid and matches.</summary>
    public async Task<OperationResult<string>> DownloadAsync(Uri source, string? sha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!string.Equals(source.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Direct installers must use HTTPS."));
        if (!IsSha256(sha256)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "A direct installer requires a valid SHA-256 checksum."));
        try
        {
            using var response = await _httpClient.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Network, $"Could not download the direct installer: HTTP {(int)response.StatusCode}."));
            if (response.Content.Headers.ContentLength is > MaximumInstallerBytes) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The direct installer exceeds the 512 MB limit."));
            Directory.CreateDirectory(_downloadDirectory);
            var target = Path.Combine(_downloadDirectory, "git-installer-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    while (true)
                    {
                        var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                        if (read == 0) break;
                        total += read;
                        if (total > MaximumInstallerBytes) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The direct installer exceeds the 512 MB limit."));
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), sha256, StringComparison.OrdinalIgnoreCase)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The direct installer checksum did not match the manifest."));
                return OperationResult<string>.Success(target);
            }
            finally
            {
                if (File.Exists(target) && !await HasExpectedChecksumAsync(target, sha256!, cancellationToken).ConfigureAwait(false)) File.Delete(target);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException exception) { return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Network, "Could not download the direct installer.", exception.Message)); }
        catch (IOException exception) { return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "Could not write the direct installer.", exception.Message)); }
    }

    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64) return false;
        try { return Convert.FromHexString(value).Length == 32; }
        catch (FormatException) { return false; }
    }

    private static async Task<bool> HasExpectedChecksumAsync(string file, string expected, CancellationToken cancellationToken)
    {
        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
        }
        return string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase);
    }
}
