using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Storage;

namespace CoreUtils.GitCore.Git.Tests;

/// <summary>Exercises workflow commands against an isolated, real Git repository.</summary>
public sealed class GitWorkflowIntegrationTests : IAsyncLifetime
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "gitcore-workflow-" + Guid.NewGuid().ToString("N"));
    private readonly string _databaseDirectory = Path.Combine(Path.GetTempPath(), "gitcore-workflow-cache-" + Guid.NewGuid().ToString("N"));
    private readonly GitProcessRunner _runner = new();
    private SqliteRepositoryStore _store = null!;
    private Repository _repository = null!;

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_path);
        await RunSetupAsync(["init", "--initial-branch=main"]);
        await RunSetupAsync(["config", "user.name", "GitCore Test"]);
        await RunSetupAsync(["config", "user.email", "gitcore-test@example.invalid"]);
        await File.WriteAllTextAsync(Path.Combine(_path, "README.md"), "initial\n");
        await RunSetupAsync(["add", "README.md"]);
        await RunSetupAsync(["commit", "-m", "initial commit"]);
        _repository = new Repository(RepositoryId.New(), _path, Path.Combine(_path, ".git"), Path.Combine(_path, ".git"), "workflow", true, DateTimeOffset.UtcNow);
        _store = new SqliteRepositoryStore(Path.Combine(_databaseDirectory, "cache.db"));
        await _store.InitializeAsync(TestContext.Current.CancellationToken);
        await _store.UpsertRepositoryAsync(_repository, TestContext.Current.CancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _store?.Dispose();
        if (Directory.Exists(_path)) Directory.Delete(_path, recursive: true);
        if (Directory.Exists(_databaseDirectory)) Directory.Delete(_databaseDirectory, recursive: true);
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task DiscoveryReusesThePersistedRepositoryIdentifier()
    {
        var service = new GitRepositoryService(_runner, _store);
        var discovered = await service.DiscoverAsync(_path, TestContext.Current.CancellationToken);

        Assert.True(discovered.IsSuccess, discovered.Failure?.Detail);
        Assert.Equal(_repository.Id, discovered.Value!.Id);
    }

    [Fact]
    public async Task InitializesAnEmptyDestinationAndClonesALocalBareRemote()
    {
        var service = new GitRepositoryService(_runner, _store);
        var parent = Path.Combine(Path.GetTempPath(), "gitcore-create-" + Guid.NewGuid().ToString("N"));
        try
        {
            var initialized = await service.InitializeAsync(Path.Combine(parent, "initialized"), "main", TestContext.Current.CancellationToken);
            Assert.True(initialized.IsSuccess, initialized.Failure?.Detail);
            Assert.True(Directory.Exists(Path.Combine(parent, "initialized", ".git")));

            Directory.CreateDirectory(parent);
            var bare = Path.Combine(parent, "remote.git");
            Assert.True((await _runner.RunAsync(parent, ["init", "--bare", bare], TestContext.Current.CancellationToken)).IsSuccess);
            var clone = await service.CloneAsync(new Uri(Path.GetFullPath(bare)).AbsoluteUri, Path.Combine(parent, "clone"), TestContext.Current.CancellationToken);
            Assert.True(clone.IsSuccess, clone.Failure?.Detail);
            Assert.True(Directory.Exists(Path.Combine(parent, "clone", ".git")));
        }
        finally
        {
            if (Directory.Exists(parent)) Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public async Task DiscardsOnlyTheExplicitTrackedOrUntrackedPath()
    {
        var repositoryService = new GitRepositoryService(_runner, _store);
        var readme = Path.Combine(_path, "README.md");
        var untracked = Path.Combine(_path, "remove-me.txt");
        await File.WriteAllTextAsync(readme, "changed\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(untracked, "temporary\n", TestContext.Current.CancellationToken);

        var restored = await repositoryService.DiscardWorkingTreeAsync(_repository, ["README.md"], TestContext.Current.CancellationToken);
        Assert.True(restored.IsSuccess, restored.Failure?.Detail);
        Assert.Equal("initial\n", await File.ReadAllTextAsync(readme, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(untracked));

        var cleaned = await repositoryService.DeleteUntrackedAsync(_repository, ["remove-me.txt"], TestContext.Current.CancellationToken);
        Assert.True(cleaned.IsSuccess, cleaned.Failure?.Detail);
        Assert.False(File.Exists(untracked));
    }

    [Fact]
    public async Task ConflictSaveRefusesToFollowAWorkingTreeSymbolicLink()
    {
        var outside = Path.Combine(Path.GetTempPath(), "gitcore-conflict-outside-" + Guid.NewGuid().ToString("N"));
        var link = Path.Combine(_path, "linked");
        try
        {
            Directory.CreateDirectory(outside);
            try { Directory.CreateSymbolicLink(link, outside); }
            catch (UnauthorizedAccessException) { return; }
            catch (PlatformNotSupportedException) { return; }

            var document = new ConflictDocument("linked/escape.txt", null, null, null, "resolved", RepositoryOperationKind.Merge);
            var saved = await new GitConflictService(_runner).SaveResultAsync(_repository, document, document.Result, TestContext.Current.CancellationToken);

            Assert.False(saved.IsSuccess);
            Assert.Equal(GitFailureCategory.Validation, saved.Failure?.Category);
            Assert.False(File.Exists(Path.Combine(outside, "escape.txt")));
        }
        finally
        {
            if (Directory.Exists(outside)) Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public async Task ConflictEditorRejectsAnOversizedWorkingTreeFile()
    {
        var path = Path.Combine(_path, "large-conflict.txt");
        await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.SetLength((8 * 1024 * 1024) + 1);

        var result = await new GitConflictService(_runner).GetConflictAsync(_repository, "large-conflict.txt", RepositoryOperationKind.Merge, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, result.Failure?.Category);
    }

    [Fact]
    public async Task DetectsTheInstalledGitCliAndSupportedVersion()
    {
        var detection = await new GitInstallationService(_runner).DetectAsync(TestContext.Current.CancellationToken);
        Assert.True(detection.IsSuccess, detection.Failure?.Detail);
        Assert.NotNull(detection.Value!.Version);
        Assert.True(detection.Value.IsSupported);
    }

    [Fact]
    public async Task AmendsTheCurrentCommitWithoutBypassingGit()
    {
        var service = new GitRepositoryService(_runner, _store);
        await File.WriteAllTextAsync(Path.Combine(_path, "README.md"), "amended\n", TestContext.Current.CancellationToken);
        Assert.True((await service.StageAllAsync(_repository, TestContext.Current.CancellationToken)).IsSuccess);
        var amended = await service.CommitAsync(_repository, "amended initial", true, TestContext.Current.CancellationToken);
        Assert.True(amended.IsSuccess, amended.Failure?.Detail);
        Assert.Equal("amended initial", amended.Value!.Subject);
        var count = await _runner.RunAsync(_path, ["rev-list", "--count", "HEAD"], TestContext.Current.CancellationToken);
        Assert.Equal("1", count.StandardOutput.Trim());
    }

    [Fact]
    public async Task BlocksDirtyBranchSwitchUnlessItCreatesAManagedTemporarySave()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        Assert.True((await workflows.CreateBranchAsync(_repository, "feature/safe-switch", null, TestContext.Current.CancellationToken)).IsSuccess);
        await File.WriteAllTextAsync(Path.Combine(_path, "README.md"), "dirty\n", TestContext.Current.CancellationToken);
        var blocked = await workflows.CheckoutBranchAsync(_repository, "feature/safe-switch", TestContext.Current.CancellationToken);
        Assert.False(blocked.IsSuccess);
        Assert.Equal(GitFailureCategory.DirtyWorkingTree, blocked.Failure!.Category);

        var switched = await workflows.CheckoutWithTemporarySaveAsync(_repository, "feature/safe-switch", "safe switch", TestContext.Current.CancellationToken);
        Assert.True(switched.IsSuccess, switched.Failure?.Detail);
        var saves = await workflows.GetTemporarySavesAsync(_repository, TestContext.Current.CancellationToken);
        Assert.Contains(saves.Value!, item => item.Description == "safe switch" && item.State == TemporarySaveState.Available);
    }

    [Fact]
    public async Task RejectsAbsoluteAndTraversalPathsBeforeInvokingGit()
    {
        var service = new GitRepositoryService(_runner, _store);

        var traversal = await service.DiscardWorkingTreeAsync(_repository, ["../outside.txt"], TestContext.Current.CancellationToken);
        var rooted = await service.DeleteUntrackedAsync(_repository, [Path.Combine(Path.GetTempPath(), "gitcore-rooted-path")], TestContext.Current.CancellationToken);

        Assert.False(traversal.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, traversal.Failure!.Category);
        Assert.False(rooted.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, rooted.Failure!.Category);
    }

    [Fact]
    public async Task PublishesRenamesAndDeletesABranchOnALocalRemote()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        var remoteDirectory = Path.Combine(Path.GetTempPath(), "gitcore-remote-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(remoteDirectory);
            Assert.True((await _runner.RunAsync(remoteDirectory, ["init", "--bare", "."], TestContext.Current.CancellationToken)).IsSuccess);
            var remote = new Uri(Path.GetFullPath(remoteDirectory)).AbsoluteUri;
            Assert.True((await workflows.AddRemoteAsync(_repository, "publish", remote, null, TestContext.Current.CancellationToken)).IsSuccess);
            Assert.True((await workflows.CreateBranchAsync(_repository, "feature/publish", null, TestContext.Current.CancellationToken)).IsSuccess);
            Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/publish", TestContext.Current.CancellationToken)).IsSuccess);

            var published = await workflows.PublishBranchAsync(_repository, "publish", "feature/publish", TestContext.Current.CancellationToken);
            Assert.True(published.IsSuccess, published.Failure?.Detail);
            var leasedPush = await workflows.PushAsync(_repository, "publish", "feature/publish", false, true, TestContext.Current.CancellationToken);
            Assert.True(leasedPush.IsSuccess, leasedPush.Failure?.Detail);
            var configured = await workflows.ConfigureUpstreamAsync(_repository, "publish", "feature/publish", TestContext.Current.CancellationToken);
            Assert.True(configured.IsSuccess, configured.Failure?.Detail);
            var preview = await workflows.GetPullPreviewAsync(_repository, "ff-only", TestContext.Current.CancellationToken);
            Assert.True(preview.IsSuccess, preview.Failure?.Detail);
            Assert.Equal("publish/feature/publish", preview.Value!.Upstream);
            Assert.Equal(0, preview.Value.Ahead);
            Assert.Equal(0, preview.Value.Behind);
            Assert.False(preview.Value.HasLocalChanges);
            Assert.True(preview.Value.IsFastForward);
            var renamed = await workflows.RenameBranchAsync(_repository, "feature/publish", "feature/renamed", TestContext.Current.CancellationToken);
            Assert.True(renamed.IsSuccess, renamed.Failure?.Detail);
            var removed = await workflows.DeleteRemoteBranchAsync(_repository, "publish", "feature/publish", TestContext.Current.CancellationToken);
            Assert.True(removed.IsSuccess, removed.Failure?.Detail);
        }
        finally
        {
            if (Directory.Exists(remoteDirectory)) Directory.Delete(remoteDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task BranchRemoteTemporarySaveAndRecoveryUseRealGitState()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        var repositoryService = new GitRepositoryService(_runner, _store);
        await File.WriteAllTextAsync(Path.Combine(_path, "feature.txt"), "commit through GitCore\n", TestContext.Current.CancellationToken);
        var staged = await repositoryService.StageAllAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(staged.IsSuccess, staged.Failure?.Detail);
        var committed = await repositoryService.CommitAsync(_repository, "commit through GitCore", false, TestContext.Current.CancellationToken);
        Assert.True(committed.IsSuccess, committed.Failure?.Detail);
        Assert.Equal("commit through GitCore", committed.Value!.Subject);

        var branch = await workflows.CreateBranchAsync(_repository, "feature/workflow", null, TestContext.Current.CancellationToken);
        Assert.True(branch.IsSuccess, branch.Failure?.Detail);
        Assert.Equal("feature/workflow", branch.Value!.ShortName);

        var checkout = await workflows.CheckoutBranchAsync(_repository, "feature/workflow", TestContext.Current.CancellationToken);
        Assert.True(checkout.IsSuccess, checkout.Failure?.Detail);

        var remote = await workflows.AddRemoteAsync(_repository, "github", "git@github.com:CoreUtils/GitCoreDesktop.git", null, TestContext.Current.CancellationToken);
        Assert.True(remote.IsSuccess, remote.Failure?.Detail);
        var remotes = await workflows.GetRemotesAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(remotes.IsSuccess, remotes.Failure?.Detail);
        Assert.Contains(remotes.Value!, item => item.Name == "github" && item.FetchUrl == "git@github.com:CoreUtils/GitCoreDesktop.git");
        await RunSetupAsync(["init", "--bare", "./remote.git"]);
        var localRemoteUrl = new Uri(Path.GetFullPath(Path.Combine(_path, "remote.git"))).AbsoluteUri;
        var updatedRemote = await workflows.UpdateRemoteAsync(_repository, "github", localRemoteUrl, localRemoteUrl, TestContext.Current.CancellationToken);
        Assert.True(updatedRemote.IsSuccess, updatedRemote.Failure?.Detail);
        var testedRemote = await workflows.TestRemoteAsync(_repository, "github", TestContext.Current.CancellationToken);
        Assert.True(testedRemote.IsSuccess, testedRemote.Failure?.Detail);
        var renamedRemote = await workflows.RenameRemoteAsync(_repository, "github", "upstream", TestContext.Current.CancellationToken);
        Assert.True(renamedRemote.IsSuccess, renamedRemote.Failure?.Detail);

        await File.WriteAllTextAsync(Path.Combine(_path, "README.md"), "changed\n", TestContext.Current.CancellationToken);
        var diff = await new GitDiffService(_runner).GetWorkingTreeDiffAsync(_repository, "README.md", false, TestContext.Current.CancellationToken);
        Assert.True(diff.IsSuccess, diff.Failure?.Detail);
        Assert.Contains(diff.Value!.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "changed");
        var temporarySave = await workflows.CreateTemporarySaveAsync(_repository, "switch safely", true, TestContext.Current.CancellationToken);
        Assert.True(temporarySave.IsSuccess, temporarySave.Failure?.Detail);
        Assert.StartsWith("gitcore:", temporarySave.Value!.Marker, StringComparison.Ordinal);
        Assert.NotEmpty(temporarySave.Value.StashObjectId);
        var persistedSaves = await workflows.GetTemporarySavesAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(persistedSaves.IsSuccess);
        Assert.Contains(persistedSaves.Value!, item => item.Id == temporarySave.Value.Id);
        var deletedSave = await workflows.DeleteTemporarySaveAsync(_repository, temporarySave.Value, TestContext.Current.CancellationToken);
        Assert.True(deletedSave.IsSuccess, deletedSave.Failure?.Detail);
        var afterDelete = await workflows.GetTemporarySavesAsync(_repository, TestContext.Current.CancellationToken);
        Assert.Contains(afterDelete.Value!, item => item.Id == temporarySave.Value.Id && item.State == TemporarySaveState.Missing);

        var recovery = await workflows.CreateRecoveryPointAsync(_repository, RepositoryOperationKind.Merge, TestContext.Current.CancellationToken);
        Assert.True(recovery.IsSuccess, recovery.Failure?.Detail);
        var point = await _runner.RunAsync(_path, ["rev-parse", "--verify", recovery.Value!.RecoveryRef], TestContext.Current.CancellationToken);
        Assert.True(point.IsSuccess, point.StandardError);
        var persistedRecovery = await workflows.GetRecoveryPointsAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(persistedRecovery.IsSuccess);
        Assert.Contains(persistedRecovery.Value!, item => item.Id == recovery.Value.Id);
        await CommitFileAsync("after-recovery.txt", "later\n", "commit after recovery point");
        var restoredRecovery = await workflows.RestoreRecoveryPointAsync(_repository, recovery.Value, TestContext.Current.CancellationToken);
        Assert.True(restoredRecovery.IsSuccess, restoredRecovery.Failure?.Detail);
        var restoredHead = await _runner.RunAsync(_path, ["rev-parse", "HEAD"], TestContext.Current.CancellationToken);
        Assert.Equal(recovery.Value.HeadBefore, restoredHead.StandardOutput.Trim());
        var reflog = await workflows.GetReflogAsync(_repository, 20, TestContext.Current.CancellationToken);
        Assert.True(reflog.IsSuccess, reflog.Failure?.Detail);
        Assert.NotEmpty(reflog.Value!);
    }

    [Fact]
    public async Task MergeConflictAndCleanRebaseCreateRecoverableGitOperations()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        var repositoryService = new GitRepositoryService(_runner, _store);
        Assert.True((await workflows.CreateBranchAsync(_repository, "feature/conflict", null, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/conflict", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("conflict.txt", "feature\n", "feature changes conflict");

        Assert.True((await workflows.CheckoutBranchAsync(_repository, "main", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("conflict.txt", "main\n", "main changes conflict");
        var merge = await workflows.MergeAsync(_repository, "feature/conflict", "no-ff", TestContext.Current.CancellationToken);
        Assert.False(merge.IsSuccess);
        var conflictedStatus = await repositoryService.GetStatusAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(conflictedStatus.IsSuccess);
        Assert.Equal(RepositoryOperationKind.Merge, conflictedStatus.Value!.ActiveOperation);
        Assert.NotEmpty(conflictedStatus.Value.Conflicts);
        var conflictService = new GitConflictService(_runner);
        var document = await conflictService.GetConflictAsync(_repository, "conflict.txt", RepositoryOperationKind.Merge, TestContext.Current.CancellationToken);
        Assert.True(document.IsSuccess, document.Failure?.Detail);
        Assert.Equal("main\n", document.Value!.Current);
        Assert.Equal("feature\n", document.Value.Incoming);
        var markerBlock = Assert.Single(ConflictMarkerParser.Parse(document.Value.Result));
        Assert.Equal("main\n", markerBlock.Current);
        Assert.Equal("feature\n", markerBlock.Incoming);
        var saved = await conflictService.SaveResultAsync(_repository, document.Value, "resolved\n", TestContext.Current.CancellationToken);
        Assert.True(saved.IsSuccess, saved.Failure?.Detail);
        var marked = await conflictService.MarkResolvedAsync(_repository, "conflict.txt", TestContext.Current.CancellationToken);
        Assert.True(marked.IsSuccess, marked.Failure?.Detail);
        var aborted = await conflictService.AbortAsync(_repository, RepositoryOperationKind.Merge, TestContext.Current.CancellationToken);
        Assert.True(aborted.IsSuccess, aborted.Failure?.Detail);

        var createRebaseBranch = await workflows.CreateBranchAsync(_repository, "feature/rebase", null, TestContext.Current.CancellationToken);
        Assert.True(createRebaseBranch.IsSuccess, $"{createRebaseBranch.Failure?.Message}: {createRebaseBranch.Failure?.Detail}");
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/rebase", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("source.txt", "source\n", "source commit");
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "main", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("base.txt", "base\n", "base commit");
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/rebase", TestContext.Current.CancellationToken)).IsSuccess);
        var rebase = await workflows.RebaseAsync(_repository, "main", TestContext.Current.CancellationToken);
        Assert.True(rebase.IsSuccess, rebase.Failure?.Detail);

        var points = await workflows.GetRecoveryPointsAsync(_repository, TestContext.Current.CancellationToken);
        Assert.True(points.IsSuccess);
        Assert.Contains(points.Value!, point => point.Operation == RepositoryOperationKind.Merge && point.State == "RequiresAttention");
        Assert.Contains(points.Value!, point => point.Operation == RepositoryOperationKind.Rebase && point.State == "Completed");
    }

    [Fact]
    public async Task ComparisonLoadsBoundedExclusiveCommitPages()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        var originalRenameContent = string.Join('\n', Enumerable.Range(1, 20).Select(static value => "line " + value.ToString(System.Globalization.CultureInfo.InvariantCulture))) + "\n";
        await CommitFileAsync("comparison-before-rename.txt", originalRenameContent, "comparison file before rename");
        Assert.True((await workflows.CreateBranchAsync(_repository, "feature/comparison", null, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/comparison", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("comparison-source.txt", "source\n", "source-only comparison commit");
        File.Move(Path.Combine(_path, "comparison-before-rename.txt"), Path.Combine(_path, "comparison-renamed.txt"));
        await File.AppendAllTextAsync(Path.Combine(_path, "comparison-renamed.txt"), "source addition\n", TestContext.Current.CancellationToken);
        await RunSetupAsync(["add", "-A"]);
        await RunSetupAsync(["commit", "-m", "rename comparison file"]);
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "main", TestContext.Current.CancellationToken)).IsSuccess);
        await CommitFileAsync("comparison-base.txt", "base\n", "base-only comparison commit");

        var comparison = await workflows.CompareBranchesAsync(_repository, "main", "feature/comparison", TestContext.Current.CancellationToken);

        Assert.True(comparison.IsSuccess, comparison.Failure?.Detail);
        Assert.Equal(2, comparison.Value!.SourceOnlyCommits);
        Assert.Equal(1, comparison.Value.BaseOnlyCommits);
        Assert.Contains(comparison.Value.SourceOnlyPage, item => item.Subject == "source-only comparison commit");
        Assert.Contains(comparison.Value.SourceOnlyPage, item => item.Subject == "rename comparison file");
        Assert.Equal("base-only comparison commit", Assert.Single(comparison.Value.BaseOnlyPage).Subject);
        Assert.Contains(comparison.Value.Files, item => item.Path == "comparison-source.txt" && item.AddedLines == 1);
        Assert.DoesNotContain(comparison.Value.Files, item => item.Path == "comparison-base.txt");
        Assert.Contains(comparison.Value.Files, item => item.Path == "comparison-renamed.txt" && item.PreviousPath == "comparison-before-rename.txt" && item.AddedLines == 1);
        var sourceDiff = await workflows.GetComparisonFileDiffAsync(_repository, "main", "feature/comparison", "comparison-source.txt", TestContext.Current.CancellationToken);
        Assert.True(sourceDiff.IsSuccess, sourceDiff.Failure?.Detail);
        Assert.Contains(sourceDiff.Value!.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "source");
        var renamedDiff = await workflows.GetComparisonFileDiffAsync(_repository, "main", "feature/comparison", "comparison-renamed.txt", TestContext.Current.CancellationToken);
        Assert.True(renamedDiff.IsSuccess, renamedDiff.Failure?.Detail);
        Assert.Contains(renamedDiff.Value!.Lines, line => line.Kind == DiffLineKind.Added && line.Text == "source addition");
        var rejectedPath = await workflows.GetComparisonFileDiffAsync(_repository, "main", "feature/comparison", "../outside.txt", TestContext.Current.CancellationToken);
        Assert.False(rejectedPath.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, rejectedPath.Failure!.Category);
        var baseTip = await _runner.RunAsync(_path, ["rev-parse", "main^{commit}"], TestContext.Current.CancellationToken);
        var sourceTip = await _runner.RunAsync(_path, ["rev-parse", "feature/comparison^{commit}"], TestContext.Current.CancellationToken);
        Assert.NotNull(await _store.GetCachedBranchComparisonAsync(_repository.Id, baseTip.StandardOutput.Trim(), sourceTip.StandardOutput.Trim(), TestContext.Current.CancellationToken));
        var cachedComparison = await workflows.CompareBranchesAsync(_repository, "main", "feature/comparison", TestContext.Current.CancellationToken);
        Assert.True(cachedComparison.IsSuccess, cachedComparison.Failure?.Detail);
        Assert.Equal(comparison.Value.SourceOnlyCommits, cachedComparison.Value!.SourceOnlyCommits);
        Assert.False(comparison.Value.IsTruncated);
    }

    [Fact]
    public async Task ComparisonCapsLargeExclusiveHistoryAtSeventyFiveCommits()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        Assert.True((await workflows.CreateBranchAsync(_repository, "feature/large-comparison", null, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/large-comparison", TestContext.Current.CancellationToken)).IsSuccess);
        for (var index = 0; index < 76; index++)
        {
            await CommitFileAsync("large-comparison.txt", index.ToString(System.Globalization.CultureInfo.InvariantCulture), "large comparison " + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        var comparison = await workflows.CompareBranchesAsync(_repository, "main", "feature/large-comparison", TestContext.Current.CancellationToken);

        Assert.True(comparison.IsSuccess, comparison.Failure?.Detail);
        Assert.Equal(76, comparison.Value!.SourceOnlyCommits);
        Assert.Equal(75, comparison.Value.SourceOnlyPage.Count);
        Assert.True(comparison.Value.IsTruncated);
    }

    [Fact]
    public async Task ComparisonCapsLargeChangedFileListsAtFiveHundredEntries()
    {
        var workflows = new GitWorkflowService(_runner, _store);
        Assert.True((await workflows.CreateBranchAsync(_repository, "feature/many-files", null, TestContext.Current.CancellationToken)).IsSuccess);
        Assert.True((await workflows.CheckoutBranchAsync(_repository, "feature/many-files", TestContext.Current.CancellationToken)).IsSuccess);
        var directory = Path.Combine(_path, "many-files");
        Directory.CreateDirectory(directory);
        for (var index = 0; index < 501; index++)
        {
            await File.WriteAllTextAsync(Path.Combine(directory, $"file-{index:D3}.txt"), "comparison\n", TestContext.Current.CancellationToken);
        }
        await RunSetupAsync(["add", "many-files"]);
        await RunSetupAsync(["commit", "-m", "add many comparison files"]);

        var comparison = await workflows.CompareBranchesAsync(_repository, "main", "feature/many-files", TestContext.Current.CancellationToken);

        Assert.True(comparison.IsSuccess, comparison.Failure?.Detail);
        Assert.Equal(500, comparison.Value!.Files.Count);
        Assert.True(comparison.Value.FilesTruncated);
    }

    [Fact]
    public async Task LocalIdentityDoesNotRequireOrModifyGlobalGitConfiguration()
    {
        var configuration = new GitConfigurationService(_runner);
        var identity = new GitIdentity(Guid.NewGuid(), "Work", "GitCore Local", "local@example.invalid", null);

        var applied = await configuration.ApplyIdentityAsync(_repository, identity, null, TestContext.Current.CancellationToken);

        Assert.True(applied.IsSuccess, applied.Failure?.Detail);
        var name = await _runner.RunAsync(_path, ["config", "--local", "user.name"], TestContext.Current.CancellationToken);
        var email = await _runner.RunAsync(_path, ["config", "--local", "user.email"], TestContext.Current.CancellationToken);
        Assert.Equal("GitCore Local", name.StandardOutput.Trim());
        Assert.Equal("local@example.invalid", email.StandardOutput.Trim());
    }

    private async Task RunSetupAsync(IReadOnlyList<string> arguments)
    {
        var result = await _runner.RunAsync(_path, arguments, TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess, result.StandardError);
    }

    private async Task CommitFileAsync(string fileName, string content, string message)
    {
        await File.WriteAllTextAsync(Path.Combine(_path, fileName), content, TestContext.Current.CancellationToken);
        await RunSetupAsync(["add", fileName]);
        await RunSetupAsync(["commit", "-m", message]);
    }
}
