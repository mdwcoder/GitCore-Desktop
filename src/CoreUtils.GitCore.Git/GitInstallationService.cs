using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Detects the official Git CLI without changing the host system.</summary>
public sealed class GitInstallationService : IGitInstallationService
{
    /// <summary>Oldest Git version supported by GitCore Desktop.</summary>
    public static readonly Version MinimumVersion = new(2, 30);
    private readonly GitProcessRunner _runner;

    /// <summary>Creates a Git installation detector.</summary>
    public GitInstallationService(GitProcessRunner runner) => _runner = runner;

    /// <inheritdoc />
    public async Task<OperationResult<GitInstallation>> DetectAsync(CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(Environment.CurrentDirectory, ["--version"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<GitInstallation>.Fail(result.Failure ?? new GitFailure(GitFailureCategory.GitMissing, "Git was not found on this computer."));
        }

        var description = result.StandardOutput.Trim();
        var version = TryParseVersion(description);
        if (version is null)
        {
            return OperationResult<GitInstallation>.Fail(new GitFailure(GitFailureCategory.GitVersionUnsupported, "Git returned an unrecognized version.", description));
        }
        var installation = new GitInstallation("git", version, version >= MinimumVersion, description);
        return installation.IsSupported
            ? OperationResult<GitInstallation>.Success(installation)
            : OperationResult<GitInstallation>.Fail(new GitFailure(GitFailureCategory.GitVersionUnsupported, $"Git {MinimumVersion} or newer is required.", description));
    }

    internal static Version? TryParseVersion(string value)
    {
        var marker = value.IndexOf("git version ", StringComparison.OrdinalIgnoreCase);
        if (marker < 0) return null;
        var token = value[(marker + "git version ".Length)..].Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (token is null) return null;
        var digits = token.TakeWhile(static character => char.IsDigit(character) || character == '.').ToArray();
        return Version.TryParse(new string(digits), out var version) ? version : null;
    }
}
