using System.Text;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Git-stage backed conflict operations for merge, rebase, stash, cherry-pick and revert flows.</summary>
public sealed class GitConflictService : IConflictService
{
    private const long MaximumConflictBytes = 8 * 1024 * 1024;
    private readonly GitProcessRunner _runner;

    /// <summary>Creates a conflict service.</summary>
    public GitConflictService(GitProcessRunner runner) => _runner = runner;

    /// <inheritdoc />
    public async Task<OperationResult<ConflictDocument>> GetConflictAsync(Repository repository, string path, RepositoryOperationKind operation, CancellationToken cancellationToken)
    {
        var pathFailure = ValidateWorkspacePath(repository, path);
        if (pathFailure is not null) return OperationResult<ConflictDocument>.Fail(pathFailure);
        var baseContent = await ReadStageAsync(repository, 1, path, cancellationToken).ConfigureAwait(false);
        if (!baseContent.IsSuccess) return OperationResult<ConflictDocument>.Fail(baseContent.Failure!);
        var currentContent = await ReadStageAsync(repository, 2, path, cancellationToken).ConfigureAwait(false);
        if (!currentContent.IsSuccess) return OperationResult<ConflictDocument>.Fail(currentContent.Failure!);
        var incomingContent = await ReadStageAsync(repository, 3, path, cancellationToken).ConfigureAwait(false);
        if (!incomingContent.IsSuccess) return OperationResult<ConflictDocument>.Fail(incomingContent.Failure!);
        var resultPath = Path.Combine(repository.Path, path);
        if (File.Exists(resultPath) && new FileInfo(resultPath).Length > MaximumConflictBytes) return OperationResult<ConflictDocument>.Fail(new GitFailure(GitFailureCategory.Validation, "The conflict file exceeds the 8 MB editor limit. Open it externally to resolve it."));
        var result = File.Exists(resultPath) ? await File.ReadAllTextAsync(resultPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false) : string.Empty;
        if (result.Contains('\0')) return OperationResult<ConflictDocument>.Fail(new GitFailure(GitFailureCategory.Validation, "Binary conflict files must be resolved with an external tool."));
        return OperationResult<ConflictDocument>.Success(new ConflictDocument(path, baseContent.Value, currentContent.Value, incomingContent.Value, result, operation));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> SaveResultAsync(Repository repository, ConflictDocument document, string result, CancellationToken cancellationToken)
    {
        var pathFailure = ValidateWorkspacePath(repository, document.Path);
        if (pathFailure is not null) return OperationResult<string>.Fail(pathFailure);
        var target = Path.GetFullPath(Path.Combine(repository.Path, document.Path));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        pathFailure = ValidateWorkspacePath(repository, document.Path);
        if (pathFailure is not null) return OperationResult<string>.Fail(pathFailure);
        await File.WriteAllTextAsync(target, result, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return OperationResult<string>.Success("Conflict result saved. Mark it resolved when reviewed.");
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> MarkResolvedAsync(Repository repository, string path, CancellationToken cancellationToken)
    {
        if (!IsSafeRelativePath(path)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The conflict path must be repository-relative."));
        var result = await _runner.RunAsync(repository.Path, ["add", "--", path], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not mark the file resolved."));
    }

    /// <inheritdoc />
    public Task<OperationResult<string>> ContinueAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken) =>
        RunOperationAsync(repository, operation, "--continue", cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<string>> AbortAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken) =>
        RunOperationAsync(repository, operation, "--abort", cancellationToken);

    private async Task<OperationResult<string?>> ReadStageAsync(Repository repository, int stage, string path, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(repository.Path, ["show", $":{stage}:{path}"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<string?>.Success(null);
        if (result.WasTruncated) return OperationResult<string?>.Fail(new GitFailure(GitFailureCategory.Validation, "A conflict stage exceeds the 8 MB editor limit. Open it externally to resolve it."));
        if (result.StandardOutput.Contains('\0')) return OperationResult<string?>.Fail(new GitFailure(GitFailureCategory.Validation, "Binary conflict stages must be resolved with an external tool."));
        return OperationResult<string?>.Success(result.StandardOutput);
    }

    private async Task<OperationResult<string>> RunOperationAsync(Repository repository, RepositoryOperationKind operation, string action, CancellationToken cancellationToken)
    {
        var command = operation switch
        {
            RepositoryOperationKind.Merge => "merge",
            RepositoryOperationKind.Rebase => "rebase",
            RepositoryOperationKind.CherryPick => "cherry-pick",
            RepositoryOperationKind.Revert => "revert",
            _ => null,
        };
        if (command is null) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "There is no continuable Git operation."));
        var result = await _runner.RunAsync(repository.Path, [command, action], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, $"Git could not {action[2..]} the operation."));
    }

    private static bool IsSafeRelativePath(string path) => !string.IsNullOrWhiteSpace(path) && !Path.IsPathRooted(path) && path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).All(static part => part is not "" and not "." and not "..");

    private static GitFailure? ValidateWorkspacePath(Repository repository, string path)
    {
        if (!IsSafeRelativePath(path)) return new GitFailure(GitFailureCategory.Validation, "The conflict path must be repository-relative.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository.Path));
        var target = Path.GetFullPath(Path.Combine(root, path));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) || root.EndsWith(Path.AltDirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, PathComparison)) return new GitFailure(GitFailureCategory.Validation, "The resolved file is outside the repository.");

        var current = root;
        foreach (var segment in path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) continue;
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                return new GitFailure(GitFailureCategory.Validation, "Conflict resolution cannot follow a symbolic link or reparse point in the working tree.");
        }

        return null;
    }

    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static GitFailure Failure(GitCommandResult result, string message) => result.Failure ?? new GitFailure(result.StandardError.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ? GitFailureCategory.Conflict : GitFailureCategory.Unknown, message, result.StandardError.Trim(), result.ExitCode);
}
