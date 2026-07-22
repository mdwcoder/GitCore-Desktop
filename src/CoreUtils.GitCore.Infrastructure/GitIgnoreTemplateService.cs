using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Applies bundled templates and keeps checksum-verified downloaded copies for offline use.</summary>
public sealed class GitIgnoreTemplateService : IGitIgnoreTemplateService
{
    private const int MaximumDownloadBytes = 2 * 1024 * 1024;
    private readonly string _manifestPath;
    private readonly string _cacheDirectory;
    private readonly HttpClient _httpClient;

    /// <summary>Creates the service using a deployed JSON manifest and an application-owned cache directory.</summary>
    public GitIgnoreTemplateService(string manifestPath, string? cacheDirectory = null, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        _manifestPath = manifestPath;
        _cacheDirectory = cacheDirectory ?? Path.Combine(AppPaths.DataDirectory, "cache", "gitignore");
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitIgnoreTemplate>> GetTemplatesAsync(CancellationToken cancellationToken)
    {
        var manifest = await ReadManifestAsync(cancellationToken).ConfigureAwait(false);
        if (manifest?.SchemaVersion != 1 || manifest.Templates is null) return [];

        var result = new List<GitIgnoreTemplate>();
        foreach (var template in manifest.Templates)
        {
            if (string.IsNullOrWhiteSpace(template.Name) || template.Lines is null) continue;
            var source = Uri.TryCreate(template.Url, UriKind.Absolute, out var parsed) ? parsed : null;
            var lines = await ReadCachedLinesAsync(template, cancellationToken).ConfigureAwait(false) ?? template.Lines;
            result.Add(new GitIgnoreTemplate(template.Name, template.Version ?? "unknown", source, template.Sha256, lines));
        }
        return result.OrderBy(static template => template.Name, StringComparer.Ordinal).ToArray();
    }

    /// <inheritdoc />
    public async Task<OperationResult<int>> RefreshAsync(CancellationToken cancellationToken)
    {
        var manifest = await ReadManifestAsync(cancellationToken).ConfigureAwait(false);
        if (manifest?.SchemaVersion != 1 || manifest.Templates is null) return OperationResult<int>.Fail(new GitFailure(GitFailureCategory.Validation, "The Git ignore template manifest is invalid."));

        var refreshed = 0;
        foreach (var template in manifest.Templates)
        {
            if (string.IsNullOrWhiteSpace(template.Name) || !Uri.TryCreate(template.Url, UriKind.Absolute, out var source)) continue;
            if (!string.Equals(source.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return OperationResult<int>.Fail(new GitFailure(GitFailureCategory.Validation, $"Template {template.Name} does not use HTTPS."));
            if (!IsSha256(template.Sha256)) return OperationResult<int>.Fail(new GitFailure(GitFailureCategory.Validation, $"Template {template.Name} is missing a valid SHA-256 checksum."));
            var downloaded = await DownloadAndCacheAsync(template, source, cancellationToken).ConfigureAwait(false);
            if (!downloaded.IsSuccess) return OperationResult<int>.Fail(downloaded.Failure!);
            refreshed++;
        }
        return OperationResult<int>.Success(refreshed);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> ApplyAsync(string repositoryPath, IReadOnlyList<string> templateNames, IReadOnlyList<string> additionalLines, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(repositoryPath) || !Directory.Exists(repositoryPath)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Select an existing repository directory."));
        var templates = await GetTemplatesAsync(cancellationToken).ConfigureAwait(false);
        var selected = templates.Where(template => templateNames.Contains(template.Name, StringComparer.Ordinal)).ToArray();
        if (selected.Length != templateNames.Distinct(StringComparer.Ordinal).Count()) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "One or more Git ignore templates are unknown."));
        if (additionalLines.Any(static line => line.Contains('\0') || line.Contains('\r') || line.Contains('\n'))) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Additional ignore lines must be single lines."));

        var target = Path.Combine(Path.GetFullPath(repositoryPath), ".gitignore");
        var existing = File.Exists(target) ? await File.ReadAllLinesAsync(target, cancellationToken).ConfigureAwait(false) : [];
        var lines = new List<string>(existing);
        var known = new HashSet<string>(existing, StringComparer.Ordinal);
        foreach (var line in selected.SelectMany(static template => template.Lines).Concat(additionalLines))
        {
            if (string.IsNullOrWhiteSpace(line) || !known.Add(line)) continue;
            lines.Add(line);
        }
        await File.WriteAllTextAsync(target, string.Join('\n', lines) + '\n', new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
        return OperationResult<string>.Success(target);
    }

    private async Task<GitIgnoreTemplateManifest?> ReadManifestAsync(CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(_manifestPath);
        return await JsonSerializer.DeserializeAsync(stream, InfrastructureJsonContext.Default.GitIgnoreTemplateManifest, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>?> ReadCachedLinesAsync(GitIgnoreTemplateManifestItem template, CancellationToken cancellationToken)
    {
        if (!IsSha256(template.Sha256)) return null;
        var cachePath = GetCachePath(template.Name!);
        if (!File.Exists(cachePath) || !await HasExpectedChecksumAsync(cachePath, template.Sha256!, cancellationToken).ConfigureAwait(false)) return null;
        return await File.ReadAllLinesAsync(cachePath, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<string>> DownloadAndCacheAsync(GitIgnoreTemplateManifestItem template, Uri source, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, source);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Network, $"Could not download template {template.Name}: HTTP {(int)response.StatusCode}."));
            if (response.Content.Headers.ContentLength is > MaximumDownloadBytes) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, $"Template {template.Name} exceeds the 2 MB download limit."));

            Directory.CreateDirectory(_cacheDirectory);
            var destination = GetCachePath(template.Name!);
            var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    var buffer = new byte[81920];
                    var total = 0;
                    while (true)
                    {
                        var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                        if (read == 0) break;
                        total += read;
                        if (total > MaximumDownloadBytes) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, $"Template {template.Name} exceeds the 2 MB download limit."));
                        hash.AppendData(buffer, 0, read);
                        await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    }
                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
                if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), template.Sha256, StringComparison.OrdinalIgnoreCase)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, $"The checksum for template {template.Name} did not match the manifest."));
                File.Move(temporary, destination, overwrite: true);
                return OperationResult<string>.Success(destination);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException exception) { return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Network, $"Could not download template {template.Name}.", exception.Message)); }
        catch (IOException exception) { return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, $"Could not cache template {template.Name}.", exception.Message)); }
    }

    private string GetCachePath(string name) => Path.Combine(_cacheDirectory, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(name))).ToLowerInvariant() + ".gitignore");

    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64) return false;
        try { return Convert.FromHexString(value).Length == 32; }
        catch (FormatException) { return false; }
    }

    private static async Task<bool> HasExpectedChecksumAsync(string path, string expected, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
        }
        return string.Equals(Convert.ToHexString(hash.GetHashAndReset()), expected, StringComparison.OrdinalIgnoreCase);
    }

}

internal sealed record GitIgnoreTemplateManifest(int SchemaVersion, GitIgnoreTemplateManifestItem[]? Templates);
internal sealed record GitIgnoreTemplateManifestItem(string? Name, string? Version, string? Url, string? Sha256, string[]? Lines);
