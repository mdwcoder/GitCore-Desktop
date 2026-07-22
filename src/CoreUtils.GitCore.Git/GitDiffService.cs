using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Loads one bounded working-tree diff at a time through the official Git CLI.</summary>
public sealed class GitDiffService : IDiffService
{
    private readonly GitProcessRunner _runner;

    /// <summary>Creates a diff service.</summary>
    public GitDiffService(GitProcessRunner runner) => _runner = runner;

    /// <inheritdoc />
    public async Task<OperationResult<DiffContent>> GetWorkingTreeDiffAsync(Repository repository, string path, bool staged, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) || path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).Any(static part => part == ".."))
        {
            return OperationResult<DiffContent>.Fail(new GitFailure(GitFailureCategory.Validation, "The diff path must be a repository-relative path."));
        }

        var arguments = new List<string> { "diff", "--no-ext-diff", "--no-color", "--find-renames" };
        if (staged) arguments.Add("--cached");
        arguments.Add("--");
        arguments.Add(path);
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, outputLimitBytes: 4 * 1024 * 1024).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<DiffContent>.Fail(result.Failure ?? new GitFailure(GitFailureCategory.Unknown, "Git could not load the diff.", result.StandardError.Trim(), result.ExitCode));
        }

        return OperationResult<DiffContent>.Success(UnifiedDiffParser.Parse(path, result.StandardOutput, result.WasTruncated));
    }
}
