using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Git CLI implementation for discovery, status, history and commits.</summary>
public sealed class GitRepositoryService : IRepositoryDiscoveryService, IRepositoryCreationService, IRepositoryStatusService, IHistoryService, ICommitService
{
    private const char FieldSeparator = '\u001f';
    private const char RecordSeparator = '\u001e';
    private readonly GitProcessRunner _runner;
    private readonly IRepositoryStore _store;

    /// <summary>Creates the Git repository service.</summary>
    public GitRepositoryService(GitProcessRunner runner, IRepositoryStore store)
    {
        _runner = runner;
        _store = store;
    }

    /// <inheritdoc />
    public async Task<OperationResult<Repository>> DiscoverAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.RepositoryInvalid, "The selected folder does not exist."));
        }

        var topLevel = await _runner.RunAsync(path, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false);
        if (!topLevel.IsSuccess)
        {
            return OperationResult<Repository>.Fail(ToFailure(topLevel, "The selected folder is not a Git repository."));
        }

        var gitDirectory = await _runner.RunAsync(path, ["rev-parse", "--absolute-git-dir"], cancellationToken).ConfigureAwait(false);
        var commonDirectory = await _runner.RunAsync(path, ["rev-parse", "--git-common-dir"], cancellationToken).ConfigureAwait(false);
        if (!gitDirectory.IsSuccess || !commonDirectory.IsSuccess)
        {
            return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.RepositoryInvalid, "Git could not resolve repository metadata."));
        }

        var repositoryPath = Path.GetFullPath(topLevel.StandardOutput.Trim());
        var recent = await _store.GetRecentRepositoriesAsync(cancellationToken).ConfigureAwait(false);
        var existing = recent.FirstOrDefault(item => PathsEqual(item.Path, repositoryPath));
        var repository = new Repository(
            existing?.Id ?? RepositoryId.New(),
            repositoryPath,
            gitDirectory.StandardOutput.Trim(),
            Path.GetFullPath(Path.Combine(repositoryPath, commonDirectory.StandardOutput.Trim())),
            Path.GetFileName(repositoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            false,
            DateTimeOffset.UtcNow);
        return OperationResult<Repository>.Success(repository);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<Repository>> GetRecentAsync(CancellationToken cancellationToken) => _store.GetRecentRepositoriesAsync(cancellationToken);

    /// <inheritdoc />
    public Task SaveAsync(Repository repository, CancellationToken cancellationToken) => _store.UpsertRepositoryAsync(repository, cancellationToken);

    /// <inheritdoc />
    public async Task<OperationResult<Repository>> InitializeAsync(string path, string initialBranch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path) || !IsSafeBranchName(initialBranch)) return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.Validation, "Provide a valid destination and initial branch."));
        var destination = Path.GetFullPath(path);
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()) return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.Validation, "The destination folder must be empty to initialize a repository."));
        Directory.CreateDirectory(destination);
        var initialize = await _runner.RunAsync(destination, ["init", $"--initial-branch={initialBranch}"], cancellationToken).ConfigureAwait(false);
        if (!initialize.IsSuccess) return OperationResult<Repository>.Fail(ToFailure(initialize, "Git could not initialize the repository."));
        var discovered = await DiscoverAsync(destination, cancellationToken).ConfigureAwait(false);
        if (discovered.IsSuccess && discovered.Value is not null) await SaveAsync(discovered.Value, cancellationToken).ConfigureAwait(false);
        return discovered;
    }

    /// <inheritdoc />
    public async Task<OperationResult<Repository>> CloneAsync(string remoteUrl, string destinationPath, CancellationToken cancellationToken)
    {
        if (!IsSupportedCloneUrl(remoteUrl) || string.IsNullOrWhiteSpace(destinationPath)) return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.Validation, "Provide a supported remote URL and destination."));
        var destination = Path.GetFullPath(destinationPath);
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any()) return OperationResult<Repository>.Fail(new GitFailure(GitFailureCategory.Validation, "The clone destination must be empty."));
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var clone = await _runner.RunAsync(parent, ["clone", remoteUrl, destination], cancellationToken).ConfigureAwait(false);
        if (!clone.IsSuccess) return OperationResult<Repository>.Fail(ToFailure(clone, "Git could not clone the remote repository."));
        var discovered = await DiscoverAsync(destination, cancellationToken).ConfigureAwait(false);
        if (discovered.IsSuccess && discovered.Value is not null) await SaveAsync(discovered.Value, cancellationToken).ConfigureAwait(false);
        return discovered;
    }

    /// <inheritdoc />
    public async Task<OperationResult<RepositoryStatus>> GetStatusAsync(Repository repository, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(repository.Path, ["status", "--porcelain=v2", "-z", "--branch"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<RepositoryStatus>.Fail(ToFailure(result, "Git could not read repository status."));
        }

        var operation = DetectOperation(repository.GitDirectory);
        var hasLock = File.Exists(Path.Combine(repository.GitDirectory, "index.lock"));
        return OperationResult<RepositoryStatus>.Success(GitStatusParser.Parse(result.StandardOutput, operation, hasLock));
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<Commit>>> GetPageAsync(Repository repository, string revision, int skip, int take, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(revision) || skip < 0 || take is <= 0 or > 250)
        {
            return OperationResult<IReadOnlyList<Commit>>.Fail(new GitFailure(GitFailureCategory.Validation, "The history page request is invalid."));
        }

        var format = $"%H{FieldSeparator}%T{FieldSeparator}%an{FieldSeparator}%ae{FieldSeparator}%aI{FieldSeparator}%P{FieldSeparator}%D{FieldSeparator}%s{FieldSeparator}%b{RecordSeparator}";
        var result = await _runner.RunAsync(repository.Path, ["log", revision, $"--skip={skip}", $"--max-count={take}", $"--format={format}", "--no-color"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            var cached = await _store.GetCachedCommitPageAsync(repository.Id, revision, skip, take, cancellationToken).ConfigureAwait(false);
            if (cached.Count > 0) return OperationResult<IReadOnlyList<Commit>>.Success(cached);
            return OperationResult<IReadOnlyList<Commit>>.Fail(ToFailure(result, "Git could not read commit history."));
        }

        var commits = new List<Commit>();
        foreach (var record in result.StandardOutput.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.TrimEnd('\r', '\n').Split(FieldSeparator);
            if (fields.Length < 9 || !DateTimeOffset.TryParse(fields[4], out var authoredAt))
            {
                continue;
            }

            commits.Add(new Commit(fields[0], fields[1], fields[7], fields[8], fields[2], fields[3], authoredAt,
                fields[5].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                fields[6].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)));
        }

        await _store.SaveCommitPageAsync(repository.Id, revision, skip, commits, cancellationToken).ConfigureAwait(false);
        return OperationResult<IReadOnlyList<Commit>>.Success(commits);
    }

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> StageAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        ChangeIndexAsync(repository, paths, true, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> UnstageAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        ChangeIndexAsync(repository, paths, false, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> StageAllAsync(Repository repository, CancellationToken cancellationToken) =>
        ChangeWholeIndexAsync(repository, ["add", "--all"], cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> UnstageAllAsync(Repository repository, CancellationToken cancellationToken) =>
        ChangeWholeIndexAsync(repository, ["restore", "--staged", "--", "."], cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> DiscardWorkingTreeAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        AreSafeRepositoryPaths(paths)
            ? ChangeWholeIndexAsync(repository, ["restore", "--worktree", "--source=HEAD", "--", .. paths], cancellationToken)
            : Task.FromResult(OperationResult<RepositoryStatus>.Fail(new GitFailure(GitFailureCategory.Validation, "Select repository-relative paths without traversal.")));

    /// <inheritdoc />
    public Task<OperationResult<RepositoryStatus>> DeleteUntrackedAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        AreSafeRepositoryPaths(paths)
            ? ChangeWholeIndexAsync(repository, ["clean", "-f", "--", .. paths], cancellationToken)
            : Task.FromResult(OperationResult<RepositoryStatus>.Fail(new GitFailure(GitFailureCategory.Validation, "Select repository-relative paths without traversal.")));

    /// <inheritdoc />
    public async Task<OperationResult<Commit>> CommitAsync(Repository repository, string message, bool amend, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return OperationResult<Commit>.Fail(new GitFailure(GitFailureCategory.Validation, "A commit message is required."));
        }

        var arguments = new List<string> { "commit", "-m", message };
        if (amend)
        {
            arguments.Add("--amend");
        }

        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, progress).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<Commit>.Fail(ToFailure(result, "Git could not create the commit."));
        }

        var page = await GetPageAsync(repository, "HEAD", 0, 1, cancellationToken).ConfigureAwait(false);
        return page.IsSuccess && page.Value is [var commit] ? OperationResult<Commit>.Success(commit) :
            OperationResult<Commit>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git created a commit but its details could not be read."));
    }

    private async Task<OperationResult<RepositoryStatus>> ChangeIndexAsync(Repository repository, IReadOnlyList<string> paths, bool stage, CancellationToken cancellationToken)
    {
        if (!AreSafeRepositoryPaths(paths))
        {
            return OperationResult<RepositoryStatus>.Fail(new GitFailure(GitFailureCategory.Validation, "Select at least one valid file."));
        }

        var arguments = new List<string>(stage ? ["add", "--"] : ["restore", "--staged", "--"]);
        arguments.AddRange(paths);
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<RepositoryStatus>.Fail(ToFailure(result, stage ? "Git could not stage the selected files." : "Git could not unstage the selected files."));
        }

        return await GetStatusAsync(repository, cancellationToken).ConfigureAwait(false);
    }

    private async Task<OperationResult<RepositoryStatus>> ChangeWholeIndexAsync(Repository repository, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (arguments.Count == 0 || arguments.Any(static argument => string.IsNullOrWhiteSpace(argument)))
        {
            return OperationResult<RepositoryStatus>.Fail(new GitFailure(GitFailureCategory.Validation, "Select at least one valid file."));
        }
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<RepositoryStatus>.Fail(ToFailure(result, "Git could not update the index."));
        }

        return await GetStatusAsync(repository, cancellationToken).ConfigureAwait(false);
    }

    private static bool PathsEqual(string left, string right) => string.Equals(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static bool IsSafeBranchName(string value) => !string.IsNullOrWhiteSpace(value) && !value.StartsWith('-') && value.IndexOfAny([' ', '~', '^', ':', '?', '*', '[', '\\']) < 0 && !value.Contains("..", StringComparison.Ordinal);

    private static bool AreSafeRepositoryPaths(IReadOnlyList<string> paths) => paths.Count > 0 && paths.All(static path =>
        !string.IsNullOrWhiteSpace(path) &&
        !Path.IsPathRooted(path) &&
        !path.Contains('\0') &&
        path.Split(['/', '\\'], StringSplitOptions.None).All(static segment => segment is not "" and not "." and not ".."));

    private static bool IsSupportedCloneUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "ssh" or "git" or "file" || (value.Contains('@') && value.Contains(':') && !value.Any(char.IsWhiteSpace));

    private static RepositoryOperationKind DetectOperation(string gitDirectory)
    {
        if (Directory.Exists(Path.Combine(gitDirectory, "rebase-merge")) || Directory.Exists(Path.Combine(gitDirectory, "rebase-apply"))) return RepositoryOperationKind.Rebase;
        if (File.Exists(Path.Combine(gitDirectory, "MERGE_HEAD"))) return RepositoryOperationKind.Merge;
        if (File.Exists(Path.Combine(gitDirectory, "CHERRY_PICK_HEAD"))) return RepositoryOperationKind.CherryPick;
        if (File.Exists(Path.Combine(gitDirectory, "REVERT_HEAD"))) return RepositoryOperationKind.Revert;
        if (File.Exists(Path.Combine(gitDirectory, "BISECT_LOG"))) return RepositoryOperationKind.Bisect;
        return RepositoryOperationKind.None;
    }

    private static GitFailure ToFailure(GitCommandResult result, string fallback) => result.Failure ?? new GitFailure(
        Categorize(result.StandardError), fallback, string.IsNullOrWhiteSpace(result.StandardError) ? null : result.StandardError.Trim(), result.ExitCode);

    private static GitFailureCategory Categorize(string stderr)
    {
        if (stderr.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase) || stderr.Contains("safe.directory", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.RepositoryUnsafe;
        if (stderr.Contains("index.lock", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.IndexLocked;
        if (stderr.Contains("would be overwritten", StringComparison.OrdinalIgnoreCase) || stderr.Contains("local changes", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.DirtyWorkingTree;
        if (stderr.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.Conflict;
        if (stderr.Contains("hook", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.HookFailed;
        if (stderr.Contains("Authentication", StringComparison.OrdinalIgnoreCase) || stderr.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)) return GitFailureCategory.Authentication;
        return GitFailureCategory.Unknown;
    }
}
