using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git;

/// <summary>Implements Git workflows with pre-operation recovery refs.</summary>
public sealed class GitWorkflowService : IGitWorkflowService
{
    private const int ComparisonCommitPageSize = 75;
    private const int ComparisonFilePageSize = 500;
    private readonly GitProcessRunner _runner;
    private readonly IRepositoryStore _store;

    /// <summary>Creates the workflow service.</summary>
    public GitWorkflowService(GitProcessRunner runner, IRepositoryStore store)
    {
        _runner = runner;
        _store = store;
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<Branch>>> GetBranchesAsync(Repository repository, CancellationToken cancellationToken)
    {
        const string format = "%(refname)%00%(refname:short)%00%(objectname)%00%(HEAD)%00%(upstream:short)%00";
        var result = await _runner.RunAsync(repository.Path, ["for-each-ref", "--format=" + format, "refs/heads", "refs/remotes"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<IReadOnlyList<Branch>>.Fail(Failure(result, "Git could not list branches."));
        var branches = new List<Branch>();
        foreach (var record in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // for-each-ref terminates each formatted record with a newline, while %00 retains empty HEAD/upstream fields.
            var fields = record.Split('\0', StringSplitOptions.None);
            if (fields.Length < 5) continue;
            var fullName = fields[0];
            branches.Add(new Branch(fullName, fields[1], fields[2], fullName.StartsWith("refs/remotes/", StringComparison.Ordinal), fields[3] == "*", string.IsNullOrWhiteSpace(fields[4]) ? null : fields[4]));
        }

        return OperationResult<IReadOnlyList<Branch>>.Success(branches);
    }

    /// <inheritdoc />
    public async Task<OperationResult<Branch>> CreateBranchAsync(Repository repository, string name, string? startPoint, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(name)) return OperationResult<Branch>.Fail(new GitFailure(GitFailureCategory.Validation, "The branch name is not valid."));
        var args = new List<string> { "branch", name };
        if (!string.IsNullOrWhiteSpace(startPoint)) args.Add(startPoint);
        var result = await _runner.RunAsync(repository.Path, args, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<Branch>.Fail(Failure(result, "Git could not create the branch."));
        var branch = (await GetBranchesAsync(repository, cancellationToken).ConfigureAwait(false)).Value?.SingleOrDefault(item => item.FullName == $"refs/heads/{name}");
        return branch is null ? OperationResult<Branch>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git created the branch but it could not be read.")) : OperationResult<Branch>.Success(branch);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> CheckoutBranchAsync(Repository repository, string name, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(name)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The branch name is not valid."));
        var status = await _runner.RunAsync(repository.Path, ["status", "--porcelain=v2", "-z"], cancellationToken).ConfigureAwait(false);
        if (!status.IsSuccess) return OperationResult<string>.Fail(Failure(status, "Git could not inspect the working tree before switching branches."));
        if (!string.IsNullOrEmpty(status.StandardOutput)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.DirtyWorkingTree, "The working tree has changes. Commit, discard, or create a temporary save before switching branches."));
        var result = await _runner.RunAsync(repository.Path, ["switch", name], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not switch branches."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> CheckoutWithTemporarySaveAsync(Repository repository, string name, string description, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(name)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The branch name is not valid."));
        var status = await _runner.RunAsync(repository.Path, ["status", "--porcelain=v2", "-z"], cancellationToken).ConfigureAwait(false);
        if (!status.IsSuccess) return OperationResult<string>.Fail(Failure(status, "Git could not inspect the working tree before switching branches."));
        if (string.IsNullOrEmpty(status.StandardOutput))
        {
            var cleanSwitch = await _runner.RunAsync(repository.Path, ["switch", name], cancellationToken).ConfigureAwait(false);
            return cleanSwitch.IsSuccess ? OperationResult<string>.Success(cleanSwitch.StandardOutput) : OperationResult<string>.Fail(Failure(cleanSwitch, "Git could not switch branches."));
        }
        var save = await CreateTemporarySaveAsync(repository, string.IsNullOrWhiteSpace(description) ? $"Before switching to {name}" : description, true, cancellationToken).ConfigureAwait(false);
        if (!save.IsSuccess) return OperationResult<string>.Fail(save.Failure!);
        var result = await _runner.RunAsync(repository.Path, ["switch", name], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess
            ? OperationResult<string>.Success(result.StandardOutput)
            : OperationResult<string>.Fail(Failure(result, "Git created a temporary save but could not switch branches. The save remains available."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RenameBranchAsync(Repository repository, string oldName, string newName, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(oldName) || !IsSafeBranchName(newName)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The branch name is not valid."));
        var result = await _runner.RunAsync(repository.Path, ["branch", "-m", oldName, newName], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not rename the branch."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> DeleteBranchAsync(Repository repository, string name, bool force, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(name)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The branch name is not valid."));
        var result = await _runner.RunAsync(repository.Path, ["branch", force ? "-D" : "-d", name], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not delete the branch."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> PublishBranchAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        if (!IsSafeRemoteName(remote) || !IsSafeBranchName(branch)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Select a valid remote and branch."));
        var startedAt = DateTimeOffset.UtcNow;
        var arguments = new[] { "push", "--progress", "--set-upstream", remote, branch };
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Push, arguments, result, startedAt, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardError) : OperationResult<string>.Fail(Failure(result, "Git could not publish the branch."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> ConfigureUpstreamAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(remote) || !IsSafeBranchName(branch)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Select a valid remote and branch."));
        var result = await _runner.RunAsync(repository.Path, ["branch", $"--set-upstream-to={remote}/{branch}", branch], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not configure the upstream."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> DeleteRemoteBranchAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        if (!IsSafeRemoteName(remote) || !IsSafeBranchName(branch)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Select a valid remote and branch."));
        var startedAt = DateTimeOffset.UtcNow;
        var arguments = new[] { "push", "--progress", remote, "--delete", branch };
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Push, arguments, result, startedAt, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardError) : OperationResult<string>.Fail(Failure(result, "Git could not delete the remote branch."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<BranchComparison>> CompareBranchesAsync(Repository repository, string baseBranch, string sourceBranch, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(baseBranch) || !IsSafeBranchName(sourceBranch))
        {
            return OperationResult<BranchComparison>.Fail(new GitFailure(GitFailureCategory.Validation, "Select valid base and source branches."));
        }

        var baseTip = await _runner.RunAsync(repository.Path, ["rev-parse", "--verify", baseBranch + "^{commit}"], cancellationToken).ConfigureAwait(false);
        var sourceTip = await _runner.RunAsync(repository.Path, ["rev-parse", "--verify", sourceBranch + "^{commit}"], cancellationToken).ConfigureAwait(false);
        if (!baseTip.IsSuccess || !sourceTip.IsSuccess) return OperationResult<BranchComparison>.Fail(new GitFailure(GitFailureCategory.Validation, "The selected branch no longer resolves to a commit."));
        var normalizedBaseTip = baseTip.StandardOutput.Trim();
        var normalizedSourceTip = sourceTip.StandardOutput.Trim();
        if (!IsObjectId(normalizedBaseTip) || !IsObjectId(normalizedSourceTip)) return OperationResult<BranchComparison>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git returned an invalid branch tip."));
        var cached = await _store.GetCachedBranchComparisonAsync(repository.Id, normalizedBaseTip, normalizedSourceTip, cancellationToken).ConfigureAwait(false);
        if (cached is not null)
        {
            return OperationResult<BranchComparison>.Success(cached with { BaseBranch = baseBranch, SourceBranch = sourceBranch });
        }

        var mergeBase = await _runner.RunAsync(repository.Path, ["merge-base", baseBranch, sourceBranch], cancellationToken).ConfigureAwait(false);
        if (!mergeBase.IsSuccess) return OperationResult<BranchComparison>.Fail(Failure(mergeBase, "Git could not calculate the merge base."));
        var count = await _runner.RunAsync(repository.Path, ["rev-list", "--left-right", "--count", $"{baseBranch}...{sourceBranch}"], cancellationToken).ConfigureAwait(false);
        if (!count.IsSuccess) return OperationResult<BranchComparison>.Fail(Failure(count, "Git could not compare the selected branches."));
        var values = count.StandardOutput.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (values.Length != 2 || !int.TryParse(values[0], out var baseOnly) || !int.TryParse(values[1], out var sourceOnly))
        {
            return OperationResult<BranchComparison>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git returned an invalid branch comparison."));
        }

        var basePage = await GetComparisonPageAsync(repository, sourceBranch + ".." + baseBranch, cancellationToken).ConfigureAwait(false);
        if (!basePage.IsSuccess) return OperationResult<BranchComparison>.Fail(basePage.Failure!);
        var sourcePage = await GetComparisonPageAsync(repository, baseBranch + ".." + sourceBranch, cancellationToken).ConfigureAwait(false);
        if (!sourcePage.IsSuccess) return OperationResult<BranchComparison>.Fail(sourcePage.Failure!);
        var statistics = await GetComparisonFileStatsAsync(repository, baseBranch + "..." + sourceBranch, cancellationToken).ConfigureAwait(false);
        if (!statistics.IsSuccess) return OperationResult<BranchComparison>.Fail(statistics.Failure!);
        var comparison = new BranchComparison(baseBranch, sourceBranch, mergeBase.StandardOutput.Trim(), baseOnly, sourceOnly, basePage.Value!, sourcePage.Value!, statistics.Value!.Files, baseOnly > ComparisonCommitPageSize || sourceOnly > ComparisonCommitPageSize, statistics.Value.IsTruncated);
        await _store.SaveBranchComparisonAsync(repository.Id, normalizedBaseTip, normalizedSourceTip, comparison, cancellationToken).ConfigureAwait(false);
        await _store.TrimBranchComparisonCacheAsync(16 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
        return OperationResult<BranchComparison>.Success(comparison);
    }

    /// <inheritdoc />
    public async Task<OperationResult<DiffContent>> GetComparisonFileDiffAsync(Repository repository, string baseBranch, string sourceBranch, string path, CancellationToken cancellationToken)
    {
        if (!IsSafeBranchName(baseBranch) || !IsSafeBranchName(sourceBranch) || !IsSafeRepositoryPath(path))
        {
            return OperationResult<DiffContent>.Fail(new GitFailure(GitFailureCategory.Validation, "Select valid branches and a repository-relative file path."));
        }

        var arguments = new[] { "diff", "--no-ext-diff", "--no-color", "--find-renames", baseBranch + "..." + sourceBranch, "--", path };
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, outputLimitBytes: 4 * 1024 * 1024).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return OperationResult<DiffContent>.Fail(Failure(result, "Git could not load the selected comparison diff."));
        }

        return OperationResult<DiffContent>.Success(UnifiedDiffParser.Parse(path, result.StandardOutput, result.WasTruncated));
    }

    private async Task<OperationResult<ComparisonFileStatistics>> GetComparisonFileStatsAsync(Repository repository, string revisionRange, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(repository.Path, ["diff", "--numstat", "--find-renames", "-z", revisionRange], cancellationToken, outputLimitBytes: 2 * 1024 * 1024).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<ComparisonFileStatistics>.Fail(Failure(result, "Git could not load comparison file statistics."));
        var stats = new List<ComparisonFileStat>(ComparisonFilePageSize);
        var truncated = result.WasTruncated;
        var records = result.StandardOutput.Split('\0', StringSplitOptions.None);
        for (var index = 0; index < records.Length; index++)
        {
            var fields = records[index].Split('\t', 3);
            if (fields.Length != 3) continue;
            var binary = fields[0] == "-" || fields[1] == "-";
            var path = fields[2];
            string? previousPath = null;
            if (path.Length == 0)
            {
                if (index + 2 >= records.Length || string.IsNullOrWhiteSpace(records[index + 2])) continue;
                previousPath = records[++index];
                path = records[++index];
            }
            if (!IsSafeRepositoryPath(path) || (previousPath is not null && !IsSafeRepositoryPath(previousPath))) continue;
            if (stats.Count >= ComparisonFilePageSize)
            {
                truncated = true;
                break;
            }
            stats.Add(new ComparisonFileStat(path, binary ? null : long.TryParse(fields[0], out var added) ? added : null, binary ? null : long.TryParse(fields[1], out var deleted) ? deleted : null, binary, previousPath));
        }
        return OperationResult<ComparisonFileStatistics>.Success(new ComparisonFileStatistics(stats, truncated));
    }

    private async Task<OperationResult<IReadOnlyList<ComparisonCommit>>> GetComparisonPageAsync(Repository repository, string revisionRange, CancellationToken cancellationToken)
    {
        const string format = "%H%x00%s%x00%an%x00%ae%x00%aI%x00";
        var result = await _runner.RunAsync(repository.Path, ["log", "--max-count=" + ComparisonCommitPageSize, "--format=" + format, "-z", revisionRange], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<IReadOnlyList<ComparisonCommit>>.Fail(Failure(result, "Git could not load exclusive comparison commits."));
        var fields = result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var commits = new List<ComparisonCommit>(Math.Min(fields.Length / 5, ComparisonCommitPageSize));
        for (var index = 0; index + 4 < fields.Length; index += 5)
        {
            if (!DateTimeOffset.TryParse(fields[index + 4], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var authoredAt)) continue;
            commits.Add(new ComparisonCommit(fields[index], fields[index + 1], fields[index + 2], fields[index + 3], authoredAt));
        }
        return OperationResult<IReadOnlyList<ComparisonCommit>>.Success(commits);
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<Remote>>> GetRemotesAsync(Repository repository, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(repository.Path, ["remote", "-v"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<IReadOnlyList<Remote>>.Fail(Failure(result, "Git could not list remotes."));
        var grouped = new Dictionary<string, (string? Fetch, string? Push)>(StringComparer.Ordinal);
        foreach (var line in result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            grouped.TryGetValue(parts[0], out var urls);
            grouped[parts[0]] = parts[2] == "(push)" ? (urls.Fetch, parts[1]) : (parts[1], urls.Push);
        }

        return OperationResult<IReadOnlyList<Remote>>.Success(grouped.Select(static pair => new Remote(pair.Key, pair.Value.Fetch ?? string.Empty, pair.Value.Push ?? pair.Value.Fetch ?? string.Empty, pair.Key == "origin")).ToArray());
    }

    /// <inheritdoc />
    public async Task<OperationResult<Remote>> AddRemoteAsync(Repository repository, string name, string fetchUrl, string? pushUrl, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(name) || !IsSupportedRemoteUrl(fetchUrl) || (!string.IsNullOrWhiteSpace(pushUrl) && !IsSupportedRemoteUrl(pushUrl)))
        {
            return OperationResult<Remote>.Fail(new GitFailure(GitFailureCategory.Validation, "The remote name or URL is not valid."));
        }
        var add = await _runner.RunAsync(repository.Path, ["remote", "add", name, fetchUrl], cancellationToken).ConfigureAwait(false);
        if (!add.IsSuccess) return OperationResult<Remote>.Fail(Failure(add, "Git could not add the remote."));
        if (!string.IsNullOrWhiteSpace(pushUrl))
        {
            var setPush = await _runner.RunAsync(repository.Path, ["remote", "set-url", "--push", name, pushUrl], cancellationToken).ConfigureAwait(false);
            if (!setPush.IsSuccess) return OperationResult<Remote>.Fail(Failure(setPush, "Git added the remote but could not configure its push URL."));
        }

        return OperationResult<Remote>.Success(new Remote(name, fetchUrl, pushUrl ?? fetchUrl, name == "origin"));
    }

    /// <inheritdoc />
    public async Task<OperationResult<Remote>> UpdateRemoteAsync(Repository repository, string name, string fetchUrl, string? pushUrl, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(name) || !IsSupportedRemoteUrl(fetchUrl) || (!string.IsNullOrWhiteSpace(pushUrl) && !IsSupportedRemoteUrl(pushUrl)))
            return OperationResult<Remote>.Fail(new GitFailure(GitFailureCategory.Validation, "The remote name or URL is not valid."));
        var fetch = await _runner.RunAsync(repository.Path, ["remote", "set-url", name, fetchUrl], cancellationToken).ConfigureAwait(false);
        if (!fetch.IsSuccess) return OperationResult<Remote>.Fail(Failure(fetch, "Git could not update the fetch URL."));
        if (!string.IsNullOrWhiteSpace(pushUrl))
        {
            var push = await _runner.RunAsync(repository.Path, ["remote", "set-url", "--push", name, pushUrl], cancellationToken).ConfigureAwait(false);
            if (!push.IsSuccess) return OperationResult<Remote>.Fail(Failure(push, "Git updated the fetch URL but could not update the push URL."));
        }
        return OperationResult<Remote>.Success(new Remote(name, fetchUrl, pushUrl ?? fetchUrl, name == "origin"));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RenameRemoteAsync(Repository repository, string oldName, string newName, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(oldName) || !IsSafeRemoteName(newName)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The remote name is not valid."));
        var result = await _runner.RunAsync(repository.Path, ["remote", "rename", oldName, newName], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not rename the remote."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RemoveRemoteAsync(Repository repository, string name, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(name)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The remote name is not valid."));
        var result = await _runner.RunAsync(repository.Path, ["remote", "remove", name], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardOutput) : OperationResult<string>.Fail(Failure(result, "Git could not remove the remote."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> TestRemoteAsync(Repository repository, string name, CancellationToken cancellationToken)
    {
        if (!IsSafeRemoteName(name)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The remote name is not valid."));
        var result = await _runner.RunAsync(repository.Path, ["ls-remote", name], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success("Remote connection succeeded.") : OperationResult<string>.Fail(Failure(result, "Git could not connect to the remote."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> FetchAsync(Repository repository, string remote, bool prune, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var args = new List<string> { "fetch", "--progress", remote };
        if (prune) args.Add("--prune");
        var result = await _runner.RunAsync(repository.Path, args, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Fetch, args, result, startedAt, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardError) : OperationResult<string>.Fail(Failure(result, "Fetch failed."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<PullPreview>> GetPullPreviewAsync(Repository repository, string strategy, CancellationToken cancellationToken)
    {
        if (strategy is not ("ff-only" or "merge" or "rebase")) return OperationResult<PullPreview>.Fail(new GitFailure(GitFailureCategory.Validation, "Select an explicit pull strategy."));
        var upstream = await _runner.RunAsync(repository.Path, ["rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{upstream}"], cancellationToken).ConfigureAwait(false);
        if (!upstream.IsSuccess) return OperationResult<PullPreview>.Fail(new GitFailure(GitFailureCategory.Validation, "The current branch has no upstream. Configure one before pulling.", upstream.StandardError.Trim(), upstream.ExitCode));
        var counts = await _runner.RunAsync(repository.Path, ["rev-list", "--left-right", "--count", "HEAD...@{upstream}"], cancellationToken).ConfigureAwait(false);
        if (!counts.IsSuccess) return OperationResult<PullPreview>.Fail(Failure(counts, "Git could not calculate incoming and outgoing commits."));
        var parts = counts.StandardOutput.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !int.TryParse(parts[0], out var ahead) || !int.TryParse(parts[1], out var behind)) return OperationResult<PullPreview>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git returned an invalid ahead/behind count."));
        var status = await _runner.RunAsync(repository.Path, ["status", "--porcelain=v2", "-z"], cancellationToken).ConfigureAwait(false);
        if (!status.IsSuccess) return OperationResult<PullPreview>.Fail(Failure(status, "Git could not inspect local changes before pulling."));
        var ancestor = await _runner.RunAsync(repository.Path, ["merge-base", "--is-ancestor", "HEAD", "@{upstream}"], cancellationToken).ConfigureAwait(false);
        return OperationResult<PullPreview>.Success(new PullPreview(upstream.StandardOutput.Trim(), ahead, behind, !string.IsNullOrEmpty(status.StandardOutput), ancestor.ExitCode == 0, strategy));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> PullAsync(Repository repository, string strategy, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var args = new List<string> { "pull", "--progress" };
        switch (strategy)
        {
            case "ff-only": args.Add("--ff-only"); break;
            case "rebase": args.Add("--rebase"); break;
            case "merge": args.Add("--no-rebase"); break;
            default: return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "Select an explicit pull strategy."));
        }

        var result = await _runner.RunAsync(repository.Path, args, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Pull, args, result, startedAt, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardError) : OperationResult<string>.Fail(Failure(result, "Pull failed."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> PushAsync(Repository repository, string remote, string? branch, bool setUpstream, bool forceWithLease, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var args = new List<string> { "push", "--progress" };
        if (setUpstream) args.Add("--set-upstream");
        if (forceWithLease) args.Add("--force-with-lease");
        args.Add(remote);
        if (!string.IsNullOrWhiteSpace(branch)) args.Add(branch);
        var result = await _runner.RunAsync(repository.Path, args, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Push, args, result, startedAt, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(result.StandardError) : OperationResult<string>.Fail(Failure(result, "Push failed."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<TemporarySave>> CreateTemporarySaveAsync(Repository repository, string description, bool includeUntracked, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var marker = $"gitcore:{id:D}";
        var args = new List<string> { "stash", "push", "-m", $"{marker} {description}" };
        if (includeUntracked) args.Add("--include-untracked");
        var stash = await _runner.RunAsync(repository.Path, args, cancellationToken).ConfigureAwait(false);
        if (!stash.IsSuccess) return OperationResult<TemporarySave>.Fail(Failure(stash, "Git could not create a temporary save."));
        var oid = await _runner.RunAsync(repository.Path, ["rev-parse", "refs/stash"], cancellationToken).ConfigureAwait(false);
        var head = await _runner.RunAsync(repository.Path, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
        var branch = await _runner.RunAsync(repository.Path, ["branch", "--show-current"], cancellationToken).ConfigureAwait(false);
        if (!oid.IsSuccess || !head.IsSuccess) return OperationResult<TemporarySave>.Fail(new GitFailure(GitFailureCategory.Unknown, "Git created a temporary save but it could not be identified."));
        var temporarySave = new TemporarySave(id, repository.Id, marker, oid.StandardOutput.Trim(), branch.IsSuccess ? branch.StandardOutput.Trim() : "", head.StandardOutput.Trim(), description, DateTimeOffset.UtcNow, includeUntracked, TemporarySaveState.Available);
        await _store.SaveTemporarySaveAsync(temporarySave, cancellationToken).ConfigureAwait(false);
        return OperationResult<TemporarySave>.Success(temporarySave);
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<TemporarySave>>> GetTemporarySavesAsync(Repository repository, CancellationToken cancellationToken) =>
        OperationResult<IReadOnlyList<TemporarySave>>.Success(await _store.GetTemporarySavesAsync(repository.Id, cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public async Task<OperationResult<string>> RestoreTemporarySaveAsync(Repository repository, TemporarySave temporarySave, bool removeAfterSuccess, CancellationToken cancellationToken)
    {
        await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Applying, cancellationToken).ConfigureAwait(false);
        var apply = await _runner.RunAsync(repository.Path, ["stash", "apply", temporarySave.StashObjectId], cancellationToken).ConfigureAwait(false);
        if (!apply.IsSuccess)
        {
            await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, apply.StandardError.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ? TemporarySaveState.Conflict : TemporarySaveState.Available, cancellationToken).ConfigureAwait(false);
            return OperationResult<string>.Fail(Failure(apply, "Git could not restore the temporary save."));
        }

        if (removeAfterSuccess)
        {
            var stashReference = await FindStashReferenceAsync(repository, temporarySave, cancellationToken).ConfigureAwait(false);
            if (stashReference is null)
            {
                await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Applied, cancellationToken).ConfigureAwait(false);
                return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Unknown, "The temporary save was restored but its tracked stash reference no longer exists."));
            }
            var drop = await _runner.RunAsync(repository.Path, ["stash", "drop", stashReference], cancellationToken).ConfigureAwait(false);
            if (!drop.IsSuccess)
            {
                await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Applied, cancellationToken).ConfigureAwait(false);
                return OperationResult<string>.Fail(Failure(drop, "The temporary save was restored but Git could not remove its stash entry."));
            }

            await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Missing, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Applied, cancellationToken).ConfigureAwait(false);
        }

        return OperationResult<string>.Success(apply.StandardOutput);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> DeleteTemporarySaveAsync(Repository repository, TemporarySave temporarySave, CancellationToken cancellationToken)
    {
        var stashReference = await FindStashReferenceAsync(repository, temporarySave, cancellationToken).ConfigureAwait(false);
        if (stashReference is null)
        {
            await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Missing, cancellationToken).ConfigureAwait(false);
            return OperationResult<string>.Success("The temporary save was already absent from Git.");
        }
        var drop = await _runner.RunAsync(repository.Path, ["stash", "drop", stashReference], cancellationToken).ConfigureAwait(false);
        if (!drop.IsSuccess) return OperationResult<string>.Fail(Failure(drop, "Git could not delete the temporary save."));
        await _store.UpdateTemporarySaveStateAsync(temporarySave.Id, TemporarySaveState.Missing, cancellationToken).ConfigureAwait(false);
        return OperationResult<string>.Success(drop.StandardOutput);
    }

    /// <inheritdoc />
    public async Task<OperationResult<RecoveryPoint>> CreateRecoveryPointAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken)
    {
        var head = await _runner.RunAsync(repository.Path, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
        if (!head.IsSuccess) return OperationResult<RecoveryPoint>.Fail(Failure(head, "Git could not create a recovery point."));
        var id = Guid.NewGuid();
        var recoveryRef = $"refs/gitcore/recovery/{id:D}";
        var update = await _runner.RunAsync(repository.Path, ["update-ref", recoveryRef, head.StandardOutput.Trim()], cancellationToken).ConfigureAwait(false);
        if (!update.IsSuccess) return OperationResult<RecoveryPoint>.Fail(Failure(update, "Git could not write a recovery ref."));
        var recoveryPoint = new RecoveryPoint(id, repository.Id, operation, recoveryRef, head.StandardOutput.Trim(), null, DateTimeOffset.UtcNow, null, "Created");
        await _store.SaveRecoveryPointAsync(recoveryPoint, cancellationToken).ConfigureAwait(false);
        return OperationResult<RecoveryPoint>.Success(recoveryPoint);
    }

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<RecoveryPoint>>> GetRecoveryPointsAsync(Repository repository, CancellationToken cancellationToken) =>
        OperationResult<IReadOnlyList<RecoveryPoint>>.Success(await _store.GetRecoveryPointsAsync(repository.Id, cancellationToken).ConfigureAwait(false));

    /// <inheritdoc />
    public async Task<OperationResult<IReadOnlyList<ReflogEntry>>> GetReflogAsync(Repository repository, int take, CancellationToken cancellationToken)
    {
        if (take is <= 0 or > 500) return OperationResult<IReadOnlyList<ReflogEntry>>.Fail(new GitFailure(GitFailureCategory.Validation, "The reflog page size is invalid."));
        // Git does not expose a dedicated reflog timestamp placeholder across all supported versions.
        // Commit timestamp is stable and still provides useful chronological context for recovery.
        const string format = "%H%x00%gD%x00%gN%x00%gE%x00%ct%x00%gs%x00";
        var result = await _runner.RunAsync(repository.Path, ["reflog", "show", $"--max-count={take}", $"--format={format}"], cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess) return OperationResult<IReadOnlyList<ReflogEntry>>.Fail(Failure(result, "Git could not read the reflog."));
        var entries = new List<ReflogEntry>();
        foreach (var record in result.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0', StringSplitOptions.None);
            if (fields.Length < 6 || !long.TryParse(fields[4], out var unixTimestamp)) continue;
            var occurredAt = DateTimeOffset.FromUnixTimeSeconds(unixTimestamp);
            entries.Add(new ReflogEntry(fields[0], fields[1], fields[2], fields[3], occurredAt, fields[5]));
        }
        return OperationResult<IReadOnlyList<ReflogEntry>>.Success(entries);
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RestoreRecoveryPointAsync(Repository repository, RecoveryPoint recoveryPoint, CancellationToken cancellationToken)
    {
        if (recoveryPoint.RepositoryId != repository.Id || !recoveryPoint.RecoveryRef.StartsWith("refs/gitcore/recovery/", StringComparison.Ordinal)) return OperationResult<string>.Fail(new GitFailure(GitFailureCategory.Validation, "The recovery point does not belong to this repository."));
        var safety = await CreateRecoveryPointAsync(repository, RepositoryOperationKind.Reset, cancellationToken).ConfigureAwait(false);
        if (!safety.IsSuccess) return OperationResult<string>.Fail(safety.Failure!);
        var startedAt = DateTimeOffset.UtcNow;
        var arguments = new[] { "reset", "--hard", recoveryPoint.RecoveryRef };
        var reset = await _runner.RunAsync(repository.Path, arguments, cancellationToken).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Reset, arguments, reset, startedAt, cancellationToken, safety.Value!.HeadBefore).ConfigureAwait(false);
        await CompleteRecoveryPointAsync(repository, safety.Value!, reset.IsSuccess ? "Completed" : "RequiresAttention", cancellationToken).ConfigureAwait(false);
        return reset.IsSuccess ? OperationResult<string>.Success(safety.Value.RecoveryRef) : OperationResult<string>.Fail(Failure(reset, "Git could not restore the recovery point."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> MergeAsync(Repository repository, string sourceBranch, string strategy, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        var recovery = await CreateRecoveryPointAsync(repository, RepositoryOperationKind.Merge, cancellationToken).ConfigureAwait(false);
        if (!recovery.IsSuccess) return OperationResult<string>.Fail(recovery.Failure!);
        var args = new List<string> { "merge" };
        if (strategy is "ff-only" or "no-ff" or "squash") args.Add("--" + strategy);
        args.Add(sourceBranch);
        var startedAt = DateTimeOffset.UtcNow;
        var result = await _runner.RunAsync(repository.Path, args, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Merge, args, result, startedAt, cancellationToken, recovery.Value!.HeadBefore).ConfigureAwait(false);
        await CompleteRecoveryPointAsync(repository, recovery.Value!, result.IsSuccess ? "Completed" : "RequiresAttention", cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(recovery.Value!.RecoveryRef) : OperationResult<string>.Fail(Failure(result, "Merge requires attention or failed."));
    }

    /// <inheritdoc />
    public async Task<OperationResult<string>> RebaseAsync(Repository repository, string baseBranch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null)
    {
        var recovery = await CreateRecoveryPointAsync(repository, RepositoryOperationKind.Rebase, cancellationToken).ConfigureAwait(false);
        if (!recovery.IsSuccess) return OperationResult<string>.Fail(recovery.Failure!);
        var arguments = new[] { "rebase", baseBranch };
        var startedAt = DateTimeOffset.UtcNow;
        var result = await _runner.RunAsync(repository.Path, arguments, cancellationToken, progress).ConfigureAwait(false);
        await LogAsync(repository, RepositoryOperationKind.Rebase, arguments, result, startedAt, cancellationToken, recovery.Value!.HeadBefore).ConfigureAwait(false);
        await CompleteRecoveryPointAsync(repository, recovery.Value!, result.IsSuccess ? "Completed" : "RequiresAttention", cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? OperationResult<string>.Success(recovery.Value!.RecoveryRef) : OperationResult<string>.Fail(Failure(result, "Rebase requires attention or failed."));
    }

    private static GitFailure Failure(GitCommandResult result, string message) => result.Failure ?? new GitFailure(result.StandardError.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ? GitFailureCategory.Conflict : GitFailureCategory.Unknown, message, result.StandardError.Trim(), result.ExitCode);

    private static bool IsSafeBranchName(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !value.StartsWith('-') &&
        !value.Contains("..", StringComparison.Ordinal) &&
        !value.EndsWith('.') &&
        value.IndexOfAny([' ', '~', '^', ':', '?', '*', '[', '\\']) < 0;

    private static bool IsSafeRepositoryPath(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !Path.IsPathRooted(value) &&
        value.Split(['/', '\\'], StringSplitOptions.None).All(static part => part is not ".." and not "");

    private static bool IsObjectId(string value) => value.Length is 40 or 64 && value.All(static character => char.IsAsciiHexDigit(character));

    private sealed record ComparisonFileStatistics(IReadOnlyList<ComparisonFileStat> Files, bool IsTruncated);

    private static bool IsSafeRemoteName(string value) => !string.IsNullOrWhiteSpace(value) && value.All(static character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.');

    private async Task CompleteRecoveryPointAsync(Repository repository, RecoveryPoint point, string state, CancellationToken cancellationToken)
    {
        var head = await _runner.RunAsync(repository.Path, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
        await _store.CompleteRecoveryPointAsync(point.Id, head.IsSuccess ? head.StandardOutput.Trim() : null, state, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string?> FindStashReferenceAsync(Repository repository, TemporarySave temporarySave, CancellationToken cancellationToken)
    {
        var list = await _runner.RunAsync(repository.Path, ["stash", "list", "--format=%H%x00%gd%x00%s"], cancellationToken).ConfigureAwait(false);
        if (!list.IsSuccess) return null;
        foreach (var record in list.StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Split('\0', StringSplitOptions.None);
            if (fields.Length < 3) continue;
            if (string.Equals(fields[0], temporarySave.StashObjectId, StringComparison.OrdinalIgnoreCase) || fields[2].Contains(temporarySave.Marker, StringComparison.Ordinal)) return fields[1];
        }
        return null;
    }

    private static bool IsSupportedRemoteUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsWhiteSpace)) return false;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return uri.Scheme is "https" or "http" or "ssh" or "git" or "file";
        }

        var at = value.IndexOf('@');
        var colon = value.IndexOf(':');
        return at > 0 && colon > at + 1 && colon < value.Length - 1 && value.IndexOf(':', colon + 1) < 0;
    }

    private async Task LogAsync(Repository repository, RepositoryOperationKind operation, IReadOnlyList<string> arguments, GitCommandResult result, DateTimeOffset startedAt, CancellationToken cancellationToken, string? headBefore = null)
    {
        var after = await _runner.RunAsync(repository.Path, ["rev-parse", "HEAD"], cancellationToken).ConfigureAwait(false);
        await _store.LogOperationAsync(new OperationLogEntry(Guid.NewGuid(), repository.Id, operation, "git " + string.Join(' ', arguments.Select(SanitizeArgument)), result.IsSuccess ? "Succeeded" : "Failed", result.ExitCode, startedAt, (long)(DateTimeOffset.UtcNow - startedAt).TotalMilliseconds, headBefore, after.IsSuccess ? after.StandardOutput.Trim() : null), cancellationToken).ConfigureAwait(false);
    }

    private static string SanitizeArgument(string argument) => argument.Contains('@') && argument.Contains("://", StringComparison.Ordinal) ? "[remote-url]" : argument;
}
