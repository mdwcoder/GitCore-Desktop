using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Application;

/// <summary>Reads and registers repositories.</summary>
public interface IRepositoryDiscoveryService
{
    Task<OperationResult<Repository>> DiscoverAsync(string path, CancellationToken cancellationToken);
    Task<IReadOnlyList<Repository>> GetRecentAsync(CancellationToken cancellationToken);
    Task SaveAsync(Repository repository, CancellationToken cancellationToken);
}

/// <summary>Removes repository registrations and performs explicitly confirmed physical deletion.</summary>
public interface IRepositoryManagementService
{
    Task<OperationResult<string>> RemoveFromApplicationAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteRepositoryFilesAsync(Repository repository, string typedPathConfirmation, CancellationToken cancellationToken);
}

/// <summary>Creates local repositories and clones remotes without a shell.</summary>
public interface IRepositoryCreationService
{
    Task<OperationResult<Repository>> InitializeAsync(string path, string initialBranch, CancellationToken cancellationToken);
    Task<OperationResult<Repository>> CloneAsync(string remoteUrl, string destinationPath, CancellationToken cancellationToken);
}

/// <summary>Detects the Git CLI and validates its minimum supported version.</summary>
public interface IGitInstallationService
{
    Task<OperationResult<GitInstallation>> DetectAsync(CancellationToken cancellationToken);
}

/// <summary>Lists consent-required Git installation guidance appropriate to the current platform.</summary>
public interface IGitInstallationGuideService
{
    Task<IReadOnlyList<GitInstallationOption>> GetOptionsAsync(CancellationToken cancellationToken);
}

/// <summary>Runs a user-selected, allowlisted Git installation option only after explicit consent.</summary>
public interface IGitInstallationExecutor
{
    Task<OperationResult<string>> ExecuteAsync(GitInstallationOption installationOption, bool consentConfirmed, IProgress<OperationProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>Reads repository status without mutating Git state.</summary>
public interface IRepositoryStatusService
{
    Task<OperationResult<RepositoryStatus>> GetStatusAsync(Repository repository, CancellationToken cancellationToken);
}

/// <summary>Reads a paginated branch-scoped commit history.</summary>
public interface IHistoryService
{
    Task<OperationResult<IReadOnlyList<Commit>>> GetPageAsync(Repository repository, string revision, int skip, int take, CancellationToken cancellationToken);
}

/// <summary>Loads bounded working-tree diffs for the active file only.</summary>
public interface IDiffService
{
    Task<OperationResult<DiffContent>> GetWorkingTreeDiffAsync(Repository repository, string path, bool staged, CancellationToken cancellationToken);
}

/// <summary>Reads and resolves text conflicts while preserving Git's operation state.</summary>
public interface IConflictService
{
    Task<OperationResult<ConflictDocument>> GetConflictAsync(Repository repository, string path, RepositoryOperationKind operation, CancellationToken cancellationToken);
    Task<OperationResult<string>> SaveResultAsync(Repository repository, ConflictDocument document, string result, CancellationToken cancellationToken);
    Task<OperationResult<string>> MarkResolvedAsync(Repository repository, string path, CancellationToken cancellationToken);
    Task<OperationResult<string>> ContinueAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken);
    Task<OperationResult<string>> AbortAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken);
}

/// <summary>Applies Git identity and optional application-owned OpenSSH configuration locally to one repository.</summary>
public interface IGitConfigurationService
{
    Task<OperationResult<string>> ApplyIdentityAsync(Repository repository, GitIdentity identity, string? sshConfigurationPath, CancellationToken cancellationToken);
}

/// <summary>Evaluates local identity rules without modifying repository configuration.</summary>
public interface IIdentityRuleEvaluator
{
    IdentitySelection Evaluate(Repository repository, IReadOnlyList<Remote> remotes, IReadOnlyList<GitIdentity> identities, IReadOnlyList<RepositoryIdentityRule> rules);
}

/// <summary>Builds a conservative branch name from a prefix, optional ticket and human description.</summary>
public interface IBranchNameFormatter
{
    string? Format(string prefix, string? ticket, string description, string separator = "/");
}

/// <summary>Persists activation and custom branch-prefix presets without changing repository Git configuration.</summary>
public interface IBranchPresetService
{
    Task<IReadOnlyList<BranchPreset>> GetAllAsync(CancellationToken cancellationToken);
    Task<OperationResult<BranchPreset>> AddCustomAsync(string prefix, CancellationToken cancellationToken);
    Task SetEnabledAsync(BranchPreset preset, bool enabled, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteCustomAsync(BranchPreset preset, CancellationToken cancellationToken);
}

/// <summary>Creates and configures application-owned OpenSSH identities.</summary>
public interface ISshKeyService
{
    Task<OperationResult<SshIdentity>> GenerateEd25519Async(GitIdentity identity, string host, int port, string user, string identityAlias, string? passphrase, CancellationToken cancellationToken);
    Task<OperationResult<SshIdentity>> ImportPrivateKeyAsync(GitIdentity identity, string privateKeySourcePath, string host, int port, string user, string identityAlias, string? passphrase, CancellationToken cancellationToken);
    Task<OperationResult<string>> WriteConfigurationAsync(IEnumerable<SshIdentity> identities, CancellationToken cancellationToken);
    Task<OperationResult<string>> TestConnectionAsync(SshIdentity identity, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteIdentityAsync(SshIdentity identity, CancellationToken cancellationToken);
}

/// <summary>Executes staging and commit operations.</summary>
public interface ICommitService
{
    Task<OperationResult<RepositoryStatus>> StageAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken);
    Task<OperationResult<RepositoryStatus>> UnstageAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken);
    Task<OperationResult<RepositoryStatus>> StageAllAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<RepositoryStatus>> UnstageAllAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<RepositoryStatus>> DiscardWorkingTreeAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken);
    Task<OperationResult<RepositoryStatus>> DeleteUntrackedAsync(Repository repository, IReadOnlyList<string> paths, CancellationToken cancellationToken);
    Task<OperationResult<Commit>> CommitAsync(Repository repository, string message, bool amend, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
}

/// <summary>Persists a regenerable application cache.</summary>
public interface IRepositoryStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task UpsertRepositoryAsync(Repository repository, CancellationToken cancellationToken);
    Task DeleteRepositoryAsync(RepositoryId repositoryId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Repository>> GetRecentRepositoriesAsync(CancellationToken cancellationToken);
    Task SaveTemporarySaveAsync(TemporarySave temporarySave, CancellationToken cancellationToken);
    Task<IReadOnlyList<TemporarySave>> GetTemporarySavesAsync(RepositoryId repositoryId, CancellationToken cancellationToken);
    Task UpdateTemporarySaveStateAsync(Guid temporarySaveId, TemporarySaveState state, CancellationToken cancellationToken);
    Task SaveRecoveryPointAsync(RecoveryPoint recoveryPoint, CancellationToken cancellationToken);
    Task<IReadOnlyList<RecoveryPoint>> GetRecoveryPointsAsync(RepositoryId repositoryId, CancellationToken cancellationToken);
    Task CompleteRecoveryPointAsync(Guid recoveryPointId, string? headAfter, string state, CancellationToken cancellationToken);
    Task LogOperationAsync(OperationLogEntry entry, CancellationToken cancellationToken);
    Task<IReadOnlyList<OperationLogEntry>> GetOperationLogAsync(RepositoryId repositoryId, CancellationToken cancellationToken);
    Task SaveGitIdentityAsync(GitIdentity identity, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitIdentity>> GetGitIdentitiesAsync(CancellationToken cancellationToken);
    Task SaveRepositoryIdentityRuleAsync(RepositoryIdentityRule rule, CancellationToken cancellationToken);
    Task DeleteRepositoryIdentityRuleAsync(Guid ruleId, CancellationToken cancellationToken);
    Task<IReadOnlyList<RepositoryIdentityRule>> GetRepositoryIdentityRulesAsync(CancellationToken cancellationToken);
    Task SaveSshIdentityAsync(SshIdentity identity, CancellationToken cancellationToken);
    Task DeleteSshIdentityAsync(Guid identityId, CancellationToken cancellationToken);
    Task<IReadOnlyList<SshIdentity>> GetSshIdentitiesAsync(CancellationToken cancellationToken);
    Task SaveCommitPageAsync(RepositoryId repositoryId, string revision, int skip, IReadOnlyList<Commit> commits, CancellationToken cancellationToken);
    Task<IReadOnlyList<Commit>> GetCachedCommitPageAsync(RepositoryId repositoryId, string revision, int skip, int take, CancellationToken cancellationToken);
    Task<CommitCacheUsage> GetCommitCacheUsageAsync(CancellationToken cancellationToken);
    Task<CommitCacheUsage> TrimCommitCacheAsync(long maximumBytes, CancellationToken cancellationToken);
    Task<IReadOnlyList<DiffChunk>> GetDiffChunksAsync(DiffCacheKey key, CancellationToken cancellationToken);
    Task SaveDiffChunksAsync(DiffCacheKey key, IReadOnlyList<DiffChunk> chunks, CancellationToken cancellationToken);
    Task<DiffCacheUsage> GetDiffCacheUsageAsync(CancellationToken cancellationToken);
    Task<DiffCacheUsage> TrimDiffCacheAsync(long maximumBytes, CancellationToken cancellationToken);
    Task<BranchComparison?> GetCachedBranchComparisonAsync(RepositoryId repositoryId, string baseTip, string sourceTip, CancellationToken cancellationToken);
    Task SaveBranchComparisonAsync(RepositoryId repositoryId, string baseTip, string sourceTip, BranchComparison comparison, CancellationToken cancellationToken);
    Task<BranchComparisonCacheUsage> GetBranchComparisonCacheUsageAsync(CancellationToken cancellationToken);
    Task TrimBranchComparisonCacheAsync(long maximumBytes, CancellationToken cancellationToken);
    Task<MemoryMode> GetMemoryModeAsync(CancellationToken cancellationToken);
    Task SaveMemoryModeAsync(MemoryMode mode, CancellationToken cancellationToken);
    Task<IReadOnlyList<BranchPreset>> GetBranchPresetsAsync(CancellationToken cancellationToken);
    Task SaveBranchPresetAsync(BranchPreset preset, CancellationToken cancellationToken);
    Task DeleteBranchPresetAsync(Guid presetId, CancellationToken cancellationToken);
}

/// <summary>Provides memory observations without coupling the UI to process infrastructure.</summary>
public interface IMemoryMonitor
{
    MemorySnapshot Capture();
    bool IsSustainedOverThreshold(MemorySnapshot snapshot);
}

/// <summary>Provides a serialized mutation boundary for a repository.</summary>
public interface IRepositoryOperationCoordinator
{
    Task<T> ReadAsync<T>(RepositoryId repositoryId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);
    Task<T> WriteAsync<T>(RepositoryId repositoryId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);
}

/// <summary>Converts remotes into provider-specific web links.</summary>
public interface IProviderResolver
{
    bool TryParse(string remoteUrl, out RemoteAddress? address);
    PullRequestLink? BuildPullRequestLink(RemoteAddress address, string baseBranch, string headBranch);
    Uri? BuildSshSetupUri(RemoteAddress address);
    string ToSshUrl(RemoteAddress address, string sshUser = "git");
    string ToHttpsUrl(RemoteAddress address);
}

/// <summary>Opens a user-requested safe web URI with the platform default browser.</summary>
public interface IExternalNavigationService
{
    Task<OperationResult<string>> OpenUriAsync(Uri uri, CancellationToken cancellationToken);
}

/// <summary>Opens user-selected repository folders, terminals and files through platform-native launchers.</summary>
public interface IExternalToolService
{
    IReadOnlyList<ExternalEditor> GetAvailableEditors();
    Task<OperationResult<string>> OpenFolderAsync(string directory, CancellationToken cancellationToken);
    Task<OperationResult<string>> OpenTerminalAsync(string directory, CancellationToken cancellationToken);
    Task<OperationResult<string>> OpenFileAsync(string filePath, CancellationToken cancellationToken);
}

/// <summary>Lists, refreshes and safely combines checksum-verified Git ignore templates.</summary>
public interface IGitIgnoreTemplateService
{
    Task<IReadOnlyList<GitIgnoreTemplate>> GetTemplatesAsync(CancellationToken cancellationToken);
    Task<OperationResult<int>> RefreshAsync(CancellationToken cancellationToken);
    Task<OperationResult<string>> ApplyAsync(string repositoryPath, IReadOnlyList<string> templateNames, IReadOnlyList<string> additionalLines, CancellationToken cancellationToken);
}

/// <summary>Runs safe branch, synchronization, temporary-save and history-rewrite workflows.</summary>
public interface IGitWorkflowService
{
    Task<OperationResult<IReadOnlyList<Branch>>> GetBranchesAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<Branch>> CreateBranchAsync(Repository repository, string name, string? startPoint, CancellationToken cancellationToken);
    Task<OperationResult<string>> CheckoutBranchAsync(Repository repository, string name, CancellationToken cancellationToken);
    Task<OperationResult<string>> CheckoutWithTemporarySaveAsync(Repository repository, string name, string description, CancellationToken cancellationToken);
    Task<OperationResult<string>> RenameBranchAsync(Repository repository, string oldName, string newName, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteBranchAsync(Repository repository, string name, bool force, CancellationToken cancellationToken);
    Task<OperationResult<string>> PublishBranchAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<string>> ConfigureUpstreamAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteRemoteBranchAsync(Repository repository, string remote, string branch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<BranchComparison>> CompareBranchesAsync(Repository repository, string baseBranch, string sourceBranch, CancellationToken cancellationToken);
    Task<OperationResult<DiffContent>> GetComparisonFileDiffAsync(Repository repository, string baseBranch, string sourceBranch, string path, CancellationToken cancellationToken);
    Task<OperationResult<IReadOnlyList<Remote>>> GetRemotesAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<Remote>> AddRemoteAsync(Repository repository, string name, string fetchUrl, string? pushUrl, CancellationToken cancellationToken);
    Task<OperationResult<Remote>> UpdateRemoteAsync(Repository repository, string name, string fetchUrl, string? pushUrl, CancellationToken cancellationToken);
    Task<OperationResult<string>> RenameRemoteAsync(Repository repository, string oldName, string newName, CancellationToken cancellationToken);
    Task<OperationResult<string>> RemoveRemoteAsync(Repository repository, string name, CancellationToken cancellationToken);
    Task<OperationResult<string>> TestRemoteAsync(Repository repository, string name, CancellationToken cancellationToken);
    Task<OperationResult<string>> FetchAsync(Repository repository, string remote, bool prune, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<PullPreview>> GetPullPreviewAsync(Repository repository, string strategy, CancellationToken cancellationToken);
    Task<OperationResult<string>> PullAsync(Repository repository, string strategy, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<string>> PushAsync(Repository repository, string remote, string? branch, bool setUpstream, bool forceWithLease, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<TemporarySave>> CreateTemporarySaveAsync(Repository repository, string description, bool includeUntracked, CancellationToken cancellationToken);
    Task<OperationResult<IReadOnlyList<TemporarySave>>> GetTemporarySavesAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<string>> RestoreTemporarySaveAsync(Repository repository, TemporarySave temporarySave, bool removeAfterSuccess, CancellationToken cancellationToken);
    Task<OperationResult<string>> DeleteTemporarySaveAsync(Repository repository, TemporarySave temporarySave, CancellationToken cancellationToken);
    Task<OperationResult<RecoveryPoint>> CreateRecoveryPointAsync(Repository repository, RepositoryOperationKind operation, CancellationToken cancellationToken);
    Task<OperationResult<IReadOnlyList<RecoveryPoint>>> GetRecoveryPointsAsync(Repository repository, CancellationToken cancellationToken);
    Task<OperationResult<IReadOnlyList<ReflogEntry>>> GetReflogAsync(Repository repository, int take, CancellationToken cancellationToken);
    Task<OperationResult<string>> RestoreRecoveryPointAsync(Repository repository, RecoveryPoint recoveryPoint, CancellationToken cancellationToken);
    Task<OperationResult<string>> MergeAsync(Repository repository, string sourceBranch, string strategy, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
    Task<OperationResult<string>> RebaseAsync(Repository repository, string baseBranch, CancellationToken cancellationToken, IProgress<OperationProgress>? progress = null);
}
