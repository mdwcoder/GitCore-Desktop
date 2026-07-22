using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Writes only repository-local Git identity and SSH configuration.</summary>
public sealed class GitConfigurationService : IGitConfigurationService
{
    private readonly GitProcessRunner _runner;

    /// <summary>Creates the configuration service.</summary>
    public GitConfigurationService(GitProcessRunner runner) => _runner = runner;

    /// <inheritdoc />
    public async Task<OperationResult<string>> ApplyIdentityAsync(Repository repository, GitIdentity identity, string? sshConfigurationPath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(identity.UserName) || string.IsNullOrWhiteSpace(identity.Email) || identity.Email.Contains('\n') || identity.UserName.Contains('\n'))
        {
            return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "A valid local Git name and email are required."));
        }

        var name = await _runner.RunAsync(repository.Path, ["config", "--local", "user.name", identity.UserName], cancellationToken).ConfigureAwait(false);
        if (!name.IsSuccess) return OperationResult<string>.Fail(Failure(name, "Git could not set the local user name."));
        var email = await _runner.RunAsync(repository.Path, ["config", "--local", "user.email", identity.Email], cancellationToken).ConfigureAwait(false);
        if (!email.IsSuccess) return OperationResult<string>.Fail(Failure(email, "Git could not set the local email."));
        if (!string.IsNullOrWhiteSpace(sshConfigurationPath))
        {
            var fullPath = Path.GetFullPath(sshConfigurationPath);
            var sshCommand = $"ssh -F \"{fullPath.Replace("\\\"", "\\\\\"")}" + " -o IdentitiesOnly=yes";
            var ssh = await _runner.RunAsync(repository.Path, ["config", "--local", "core.sshCommand", sshCommand], cancellationToken).ConfigureAwait(false);
            if (!ssh.IsSuccess) return OperationResult<string>.Fail(Failure(ssh, "Git set the identity but could not set the local SSH configuration."));
        }

        return OperationResult<string>.Success("Applied local Git identity without changing global Git configuration.");
    }

    private static GitFailure Failure(GitCommandResult result, string message) => result.Failure ?? new GitFailure(GitFailureCategory.Unknown, message, result.StandardError.Trim(), result.ExitCode);
}
