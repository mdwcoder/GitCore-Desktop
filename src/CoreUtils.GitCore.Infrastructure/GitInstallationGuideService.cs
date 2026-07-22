using System.Text.Json;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Reads the bundled Git installation manifest and filters it for the active operating system.</summary>
public sealed class GitInstallationGuideService : IGitInstallationGuideService
{
    private readonly string _manifestPath;

    /// <summary>Creates the guide using the deployed JSON manifest.</summary>
    public GitInstallationGuideService(string manifestPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(manifestPath);
        _manifestPath = manifestPath;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitInstallationOption>> GetOptionsAsync(CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(_manifestPath);
        var manifest = await JsonSerializer.DeserializeAsync(stream, InfrastructureJsonContext.Default.GitInstallationManifest, cancellationToken).ConfigureAwait(false);
        if (manifest?.SchemaVersion != 1 || manifest.Options is null) return [];
        var platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "unknown";
        return manifest.Options.Where(option => string.Equals(option.Platform, platform, StringComparison.OrdinalIgnoreCase) && IsOptionAvailable(option.Source))
            .Select(option => new GitInstallationOption(option.Label, option.Source, option.Command, option.Arguments ?? [], option.RequiresConsent, option.Sha256))
            .ToArray();
    }

    private static bool IsOptionAvailable(string source) => !string.Equals(source, "homebrew", StringComparison.OrdinalIgnoreCase) || File.Exists("/opt/homebrew/bin/brew") || File.Exists("/usr/local/bin/brew") || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HOMEBREW_PREFIX"));

}

internal sealed record GitInstallationManifest(int SchemaVersion, string? Version, string? MinimumVersion, GitInstallationManifestOption[]? Options);
internal sealed record GitInstallationManifestOption(string Platform, string Source, string Label, string Command, string[]? Arguments, bool RequiresConsent, string? Sha256);
