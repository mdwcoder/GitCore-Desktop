using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.UI.Controls;

namespace CoreUtils.GitCore.UI.ViewModels;

/// <summary>State and commands for the application shell.</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly IRepositoryDiscoveryService _discovery;
    private readonly IRepositoryManagementService _repositoryManagement;
    private readonly IRepositoryCreationService _creation;
    private readonly IGitInstallationService _gitInstallation;
    private readonly IGitInstallationGuideService _gitInstallationGuide;
    private readonly IGitInstallationExecutor _gitInstallationExecutor;
    private readonly IRepositoryStatusService _status;
    private readonly IHistoryService _history;
    private readonly ICommitService _commits;
    private readonly IDiffService _diffs;
    private readonly IConflictService _conflicts;
    private readonly IGitWorkflowService _workflows;
    private readonly IRepositoryStore _store;
    private readonly IMemoryMonitor _memoryMonitor;
    private readonly IGitConfigurationService _configuration;
    private readonly ISshKeyService _sshKeys;
    private readonly IProviderResolver _providers;
    private readonly IIdentityRuleEvaluator _identityRules;
    private readonly IBranchNameFormatter _branchNameFormatter;
    private readonly IBranchPresetService _branchPresets;
    private readonly IExternalNavigationService _navigation;
    private readonly IExternalToolService _externalTools;
    private readonly IGitIgnoreTemplateService _gitIgnoreTemplates;
    private CancellationTokenSource? _operationCancellation;
    private Repository? _repository;
    private RepositoryStatus? _lastStatus;

    /// <summary>Creates the main view model.</summary>
    public MainWindowViewModel(IRepositoryDiscoveryService discovery, IRepositoryManagementService repositoryManagement, IRepositoryCreationService creation, IGitInstallationService gitInstallation, IGitInstallationGuideService gitInstallationGuide, IGitInstallationExecutor gitInstallationExecutor, IRepositoryStatusService status, IHistoryService history, ICommitService commits, IDiffService diffs, IConflictService conflicts, IGitWorkflowService workflows, IRepositoryStore store, IMemoryMonitor memoryMonitor, IGitConfigurationService configuration, ISshKeyService sshKeys, IProviderResolver providers, IIdentityRuleEvaluator identityRules, IBranchNameFormatter branchNameFormatter, IBranchPresetService branchPresets, IExternalNavigationService navigation, IExternalToolService externalTools, IGitIgnoreTemplateService gitIgnoreTemplates)
    {
        _discovery = discovery;
        _repositoryManagement = repositoryManagement;
        _creation = creation;
        _gitInstallation = gitInstallation;
        _gitInstallationGuide = gitInstallationGuide;
        _gitInstallationExecutor = gitInstallationExecutor;
        _status = status;
        _history = history;
        _commits = commits;
        _diffs = diffs;
        _conflicts = conflicts;
        _workflows = workflows;
        _store = store;
        _memoryMonitor = memoryMonitor;
        _configuration = configuration;
        _sshKeys = sshKeys;
        _providers = providers;
        _identityRules = identityRules;
        _branchNameFormatter = branchNameFormatter;
        _branchPresets = branchPresets;
        _navigation = navigation;
        _externalTools = externalTools;
        _gitIgnoreTemplates = gitIgnoreTemplates;
        StatusMessage = "Open a local Git repository to begin.";
    }

    /// <summary>Gets the displayed working tree change paths.</summary>
    public ObservableCollection<string> Changes { get; } = [];

    /// <summary>Gets recently registered repositories for safe reopening or removal.</summary>
    public ObservableCollection<Repository> RecentRepositories { get; } = [];

    /// <summary>Gets safe, consent-required Git installation options for this platform.</summary>
    public ObservableCollection<GitInstallationOption> GitInstallationOptions { get; } = [];

    /// <summary>Gets the displayed page of commits.</summary>
    public ObservableCollection<Commit> Commits { get; } = [];

    /// <summary>Gets local and remote branches for the active repository.</summary>
    public ObservableCollection<Branch> Branches { get; } = [];

    /// <summary>Gets configured remotes for the active repository.</summary>
    public ObservableCollection<Remote> Remotes { get; } = [];

    /// <summary>Gets managed Git stashes for the active repository.</summary>
    public ObservableCollection<TemporarySave> TemporarySaves { get; } = [];

    /// <summary>Gets recovery points for the active repository.</summary>
    public ObservableCollection<RecoveryPoint> RecoveryPoints { get; } = [];

    /// <summary>Gets recent Git reflog entries for the active repository.</summary>
    public ObservableCollection<ReflogEntry> ReflogEntries { get; } = [];

    /// <summary>Gets offline Git ignore templates declared by the bundled manifest.</summary>
    public ObservableCollection<GitIgnoreTemplate> GitIgnoreTemplates { get; } = [];

    /// <summary>Gets recently recorded, sanitized Git operations.</summary>
    public ObservableCollection<OperationLogEntry> RecentOperations { get; } = [];

    /// <summary>Gets local Git identity profiles.</summary>
    public ObservableCollection<GitIdentity> GitIdentities { get; } = [];

    /// <summary>Gets the public metadata of application-owned SSH identities.</summary>
    public ObservableCollection<SshIdentity> SshIdentities { get; } = [];

    /// <summary>Gets persisted local identity-selection rules.</summary>
    public ObservableCollection<RepositoryIdentityRule> IdentityRules { get; } = [];

    /// <summary>Gets complete marker ranges available for individual conflict resolution.</summary>
    public ObservableCollection<ConflictBlock> ConflictBlocks { get; } = [];

    /// <summary>Gets known external editors detected on the current machine.</summary>
    public ObservableCollection<ExternalEditor> ExternalEditors { get; } = [];

    /// <summary>Gets explicit pull strategies offered for the current repository.</summary>
    public IReadOnlyList<string> PullStrategies { get; } = ["ff-only", "merge", "rebase"];

    /// <summary>Gets built-in branch-prefix presets; users may still type any valid name manually.</summary>
    public ObservableCollection<BranchPreset> BranchPresets { get; } = [];

    /// <summary>Gets the bounded source-only commit page for the active branch comparison.</summary>
    public ObservableCollection<ComparisonCommit> SourceComparisonCommits { get; } = [];

    /// <summary>Gets the bounded base-only commit page for the active branch comparison.</summary>
    public ObservableCollection<ComparisonCommit> BaseComparisonCommits { get; } = [];

    /// <summary>Gets files changed by the source branch since the merge base.</summary>
    public ObservableCollection<ComparisonFileStat> ComparisonFiles { get; } = [];

    /// <summary>Gets memory/cache modes available to the user.</summary>
    public IReadOnlyList<MemoryMode> MemoryModes { get; } = [MemoryMode.Automatic, MemoryMode.ReducedMemory, MemoryMode.Performance];

    [ObservableProperty] private string _repositoryPath = string.Empty;
    [ObservableProperty] private string _cloneUrl = string.Empty;
    [ObservableProperty] private string _statusMessage;
    [ObservableProperty] private string _repositorySummary = "No repository selected";
    [ObservableProperty] private string _viewTitle = "Changes";
    [ObservableProperty] private bool _isChangesView = true;
    [ObservableProperty] private bool _isHistoryView;
    [ObservableProperty] private bool _isBranchesView;
    [ObservableProperty] private bool _isCompareView;
    [ObservableProperty] private bool _isTemporarySavesView;
    [ObservableProperty] private bool _isRecoveryView;
    [ObservableProperty] private bool _isSettingsView;
    [ObservableProperty] private bool _isConflictView;
    [ObservableProperty] private bool _isGitIgnoreView;
    [ObservableProperty] private bool _isRepositoriesView;
    [ObservableProperty] private bool _isGitSetupView;
    [ObservableProperty] private GitInstallationOption? _selectedGitInstallationOption;
    [ObservableProperty] private bool _confirmGitInstallation;
    [ObservableProperty] private Repository? _selectedRecentRepository;
    [ObservableProperty] private bool _confirmRepositoryRemoval;
    [ObservableProperty] private string _repositoryDeletionPathConfirmation = string.Empty;
    [ObservableProperty] private Branch? _selectedBranch;
    [ObservableProperty] private Remote? _selectedRemote;
    [ObservableProperty] private string _newBranchName = string.Empty;
    [ObservableProperty] private BranchPreset? _selectedBranchPreset;
    [ObservableProperty] private string _branchTicket = string.Empty;
    [ObservableProperty] private string _branchDescription = string.Empty;
    [ObservableProperty] private string _customBranchPreset = string.Empty;
    [ObservableProperty] private bool _confirmBranchPresetDeletion;
    [ObservableProperty] private string _remoteBranchName = string.Empty;
    [ObservableProperty] private string _remoteName = string.Empty;
    [ObservableProperty] private string _remoteRenameTarget = string.Empty;
    [ObservableProperty] private string _remoteFetchUrl = string.Empty;
    [ObservableProperty] private string _remotePushUrl = string.Empty;
    [ObservableProperty] private bool _confirmRemoteRemoval;
    [ObservableProperty] private bool _confirmBranchDeletion;
    [ObservableProperty] private bool _confirmRemoteBranchDeletion;
    [ObservableProperty] private bool _confirmHistoryRewrite;
    [ObservableProperty] private bool _confirmDiscard;
    [ObservableProperty] private bool _confirmTemporarySaveDeletion;
    [ObservableProperty] private bool _confirmRecoveryRestore;
    [ObservableProperty] private string _pullStrategy = "ff-only";
    [ObservableProperty] private PullPreview? _pullPreview;
    [ObservableProperty] private string _pullPreviewSummary = "Preview Pull before executing it.";
    [ObservableProperty] private bool _confirmPull;
    [ObservableProperty] private string _baseBranch = string.Empty;
    [ObservableProperty] private string _sourceBranch = string.Empty;
    [ObservableProperty] private string _comparisonSummary = "Choose a base and source branch to compare.";
    [ObservableProperty] private ComparisonFileStat? _selectedComparisonFile;
    [ObservableProperty] private string _historyRevision = "HEAD";
    [ObservableProperty] private string _historySearch = string.Empty;
    [ObservableProperty] private int _historySkip;
    [ObservableProperty] private string _historySummary = "No history loaded.";
    [ObservableProperty] private string _gitIgnoreTemplateNames = string.Empty;
    [ObservableProperty] private string _gitIgnoreAdditionalLines = string.Empty;
    private IReadOnlyList<Commit> _historyPage = [];
    [ObservableProperty] private TemporarySave? _selectedTemporarySave;
    [ObservableProperty] private RecoveryPoint? _selectedRecoveryPoint;
    [ObservableProperty] private string _commitMessage = string.Empty;
    [ObservableProperty] private bool _amendCommit;
    [ObservableProperty] private bool _saveChangesBeforeSwitch;
    [ObservableProperty] private bool _isOperationRunning;
    [ObservableProperty] private string _operationProgressText = string.Empty;
    [ObservableProperty] private bool _forceWithLease;
    [ObservableProperty] private bool _confirmForceWithLease;
    [ObservableProperty] private string? _selectedChange;
    [ObservableProperty] private DiffDocument? _displayedDiff;
    [ObservableProperty] private string _diffSummary = "Select a changed file and choose View diff.";
    [ObservableProperty] private double _diffVerticalOffset;
    [ObservableProperty] private double _diffMaximumOffset;
    [ObservableProperty] private string _conflictBase = string.Empty;
    [ObservableProperty] private string _conflictCurrent = string.Empty;
    [ObservableProperty] private string _conflictIncoming = string.Empty;
    [ObservableProperty] private string _conflictCurrentLabel = "Current content";
    [ObservableProperty] private string _conflictIncomingLabel = "Incoming content";
    [ObservableProperty] private string _conflictResult = string.Empty;
    [ObservableProperty] private string _conflictPath = string.Empty;
    [ObservableProperty] private ConflictBlock? _selectedConflictBlock;
    [ObservableProperty] private MemoryMode _memoryMode = MemoryMode.Automatic;
    [ObservableProperty] private string _memoryUsage = "Memory has not been measured in this session.";
    [ObservableProperty] private bool _isMemoryAlertVisible;
    [ObservableProperty] private GitIdentity? _selectedGitIdentity;
    [ObservableProperty] private SshIdentity? _selectedSshIdentity;
    [ObservableProperty] private bool _confirmSshIdentityDeletion;
    [ObservableProperty] private string _identityName = string.Empty;
    [ObservableProperty] private string _identityUserName = string.Empty;
    [ObservableProperty] private string _identityEmail = string.Empty;
    [ObservableProperty] private string _sshHost = "github.com";
    [ObservableProperty] private string _sshUser = "git";
    [ObservableProperty] private string _sshAlias = string.Empty;
    [ObservableProperty] private string _sshPassphrase = string.Empty;
    [ObservableProperty] private string _sshPrivateKeyImportPath = string.Empty;
    [ObservableProperty] private RepositoryIdentityRule? _selectedIdentityRule;
    [ObservableProperty] private string _identityRuleHost = string.Empty;
    [ObservableProperty] private string _identityRuleOwner = string.Empty;
    [ObservableProperty] private string _identityRuleRepositoryName = string.Empty;
    [ObservableProperty] private string _identityRuleLocalPathPrefix = string.Empty;
    [ObservableProperty] private int _identityRulePriority;
    [ObservableProperty] private bool _confirmIdentityRuleDeletion;
    private ConflictDocument? ConflictDocument { get; set; }

    [RelayCommand]
    private async Task AddRepositoryAsync()
    {
        var result = await _discovery.DiscoverAsync(RepositoryPath, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusMessage = result.Failure?.Message ?? "Could not open the repository.";
            return;
        }

        _repository = result.Value;
        await _discovery.SaveAsync(_repository, CancellationToken.None);
        StatusMessage = $"Opened {_repository.DisplayName}.";
        await RefreshChangesAsync();
        await RefreshBranchesAndRemotesAsync();
        await SuggestIdentityAsync();
    }

    /// <summary>Checks Git once the desktop window is ready to display user-facing failures.</summary>
    public async Task InitializeAsync()
    {
        var git = await _gitInstallation.DetectAsync(CancellationToken.None);
        StatusMessage = git.IsSuccess && git.Value is not null
            ? $"{git.Value.Description} detected. Open, initialize, or clone a repository to begin."
            : git.Failure?.Message ?? "Git was not detected.";
    }

    /// <summary>Samples memory for the window lifetime without retaining repository data.</summary>
    public Task ObserveMemoryAsync() => RefreshMemoryAsync();

    [RelayCommand]
    private async Task InitializeRepositoryAsync()
    {
        var result = await _creation.InitializeAsync(RepositoryPath, "main", CancellationToken.None);
        await ActivateCreatedRepositoryAsync(result, "Initialized");
    }

    [RelayCommand]
    private async Task CloneRepositoryAsync()
    {
        var result = await _creation.CloneAsync(CloneUrl, RepositoryPath, CancellationToken.None);
        await ActivateCreatedRepositoryAsync(result, "Cloned");
    }

    [RelayCommand] private async Task ShowChangesAsync() { SetView("Changes"); await RefreshChangesAsync(); }

    [RelayCommand]
    private async Task ShowRepositoriesAsync()
    {
        SetView("Repositories");
        Replace(RecentRepositories, await _discovery.GetRecentAsync(CancellationToken.None));
        StatusMessage = RecentRepositories.Count == 0 ? "No repositories have been registered yet." : "Select a repository to open or remove.";
    }

    [RelayCommand]
    private async Task ShowGitSetupAsync()
    {
        SetView("Git setup");
        Replace(GitInstallationOptions, await _gitInstallationGuide.GetOptionsAsync(CancellationToken.None));
        SelectedGitInstallationOption ??= GitInstallationOptions.FirstOrDefault();
        StatusMessage = GitInstallationOptions.Count == 0 ? "No installation option is available for this platform. Install Git manually, then restart GitCore Desktop." : "Select an option, review its command and explicitly confirm before running it. GitCore Desktop never stores sudo credentials.";
    }

    [RelayCommand]
    private async Task ExecuteSelectedGitInstallationAsync()
    {
        if (SelectedGitInstallationOption is null) { StatusMessage = "Select a Git installation option first."; return; }
        if (!ConfirmGitInstallation) { StatusMessage = "Confirm the selected Git installation before continuing."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _gitInstallationExecutor.ExecuteAsync(SelectedGitInstallationOption, consentConfirmed: true, progress, token);
            ConfirmGitInstallation = false;
            StatusMessage = result.IsSuccess ? result.Value! : result.Failure?.Message ?? "The Git installation command failed.";
            if (result.IsSuccess)
            {
                var installation = await _gitInstallation.DetectAsync(token);
                if (installation.IsSuccess && installation.Value?.IsSupported == true) StatusMessage = $"{result.Value} Detected {installation.Value.Description}.";
            }
        }
        catch (OperationCanceledException) { StatusMessage = "Git installation was cancelled."; }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task OpenSelectedRecentRepositoryAsync()
    {
        if (SelectedRecentRepository is null) { StatusMessage = "Select a registered repository first."; return; }
        RepositoryPath = SelectedRecentRepository.Path;
        await AddRepositoryAsync();
        if (_repository is not null) SetView("Changes");
    }

    [RelayCommand]
    private async Task OpenActiveRepositoryFolderAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _externalTools.OpenFolderAsync(_repository!.Path, CancellationToken.None);
        StatusMessage = result.IsSuccess ? result.Value! : result.Failure?.Message ?? "Could not open the repository folder.";
    }

    [RelayCommand]
    private async Task OpenActiveRepositoryTerminalAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _externalTools.OpenTerminalAsync(_repository!.Path, CancellationToken.None);
        StatusMessage = result.IsSuccess ? result.Value! : result.Failure?.Message ?? "Could not open a terminal for the repository.";
    }

    [RelayCommand]
    private async Task RemoveSelectedRecentRepositoryAsync()
    {
        if (SelectedRecentRepository is null) { StatusMessage = "Select a registered repository first."; return; }
        if (!ConfirmRepositoryRemoval) { StatusMessage = "Confirm removal from GitCore Desktop. Repository files will remain untouched."; return; }
        var target = SelectedRecentRepository;
        var result = await _repositoryManagement.RemoveFromApplicationAsync(target, CancellationToken.None);
        ConfirmRepositoryRemoval = false;
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not remove the repository registration."; return; }
        if (_repository?.Id == target.Id) ClearActiveRepository();
        await ShowRepositoriesAsync();
        StatusMessage = result.Value!;
    }

    [RelayCommand]
    private async Task DeleteSelectedRecentRepositoryAsync()
    {
        if (SelectedRecentRepository is null) { StatusMessage = "Select a registered repository first."; return; }
        if (!ConfirmRepositoryRemoval) { StatusMessage = "First confirm that permanent repository deletion is intended."; return; }
        var target = SelectedRecentRepository;
        var result = await _repositoryManagement.DeleteRepositoryFilesAsync(target, RepositoryDeletionPathConfirmation, CancellationToken.None);
        ConfirmRepositoryRemoval = false;
        RepositoryDeletionPathConfirmation = string.Empty;
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not permanently delete the repository."; return; }
        if (_repository?.Id == target.Id) ClearActiveRepository();
        await ShowRepositoriesAsync();
        StatusMessage = result.Value!;
    }

    [RelayCommand]
    private async Task StageAllAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _commits.StageAllAsync(_repository!, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Staged all working tree changes." : result.Failure?.Message ?? "Could not stage changes.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task UnstageAllAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _commits.UnstageAllAsync(_repository!, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Unstaged all changes." : result.Failure?.Message ?? "Could not unstage changes.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task StageSelectedAsync()
    {
        if (!TryGetSelectedChange(out var path, out _)) return;
        var result = await _commits.StageAsync(_repository!, [path], CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Staged {path}." : result.Failure?.Message ?? "Could not stage the selected file.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task UnstageSelectedAsync()
    {
        if (!TryGetSelectedChange(out var path, out _)) return;
        var result = await _commits.UnstageAsync(_repository!, [path], CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Unstaged {path}." : result.Failure?.Message ?? "Could not unstage the selected file.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task DiscardSelectedAsync()
    {
        if (!TryGetSelectedChange(out var path, out var staged)) return;
        if (staged) { StatusMessage = "Unstage the file before discarding its working tree content."; return; }
        if (!ConfirmDiscard) { StatusMessage = $"Confirm that the contents of {path} can be permanently discarded."; return; }
        var untracked = SelectedChange!.StartsWith("Untracked:", StringComparison.Ordinal);
        var result = untracked
            ? await _commits.DeleteUntrackedAsync(_repository!, [path], CancellationToken.None)
            : await _commits.DiscardWorkingTreeAsync(_repository!, [path], CancellationToken.None);
        ConfirmDiscard = false;
        StatusMessage = result.IsSuccess ? (untracked ? $"Deleted untracked file {path}." : $"Discarded working tree changes in {path}.") : result.Failure?.Message ?? "Could not discard the selected file.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task CommitAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _commits.CommitAsync(_repository!, CommitMessage, AmendCommit, CancellationToken.None);
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not create the commit."; return; }
        CommitMessage = string.Empty;
        AmendCommit = false;
        StatusMessage = $"Created commit {result.Value!.Hash[..Math.Min(12, result.Value.Hash.Length)]}.";
        await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task ShowDiffAsync()
    {
        if (!EnsureRepository() || string.IsNullOrWhiteSpace(SelectedChange)) { StatusMessage = "Select a changed file first."; return; }
        var separator = SelectedChange.LastIndexOf(" · ", StringComparison.Ordinal);
        if (separator < 0 || separator + 3 >= SelectedChange.Length) { StatusMessage = "The selected change has no diffable path."; return; }
        var staged = SelectedChange.StartsWith("Staged:", StringComparison.Ordinal);
        var path = SelectedChange[(separator + 3)..];
        var result = await _diffs.GetWorkingTreeDiffAsync(_repository!, path, staged, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? "Could not load the diff."; return; }
        ShowDiff(result.Value, path);
    }

    [RelayCommand]
    private async Task OpenConflictAsync()
    {
        if (!EnsureRepository() || string.IsNullOrWhiteSpace(SelectedChange) || !SelectedChange.StartsWith("Conflicts:", StringComparison.Ordinal)) { StatusMessage = "Select a conflicted file first."; return; }
        await RefreshChangesAsync();
        if (_lastStatus is null || _lastStatus.ActiveOperation == RepositoryOperationKind.None) { StatusMessage = "No active Git conflict operation was found."; return; }
        var separator = SelectedChange.LastIndexOf(" · ", StringComparison.Ordinal);
        if (separator < 0) { StatusMessage = "The selected conflict has no valid path."; return; }
        var document = await _conflicts.GetConflictAsync(_repository!, SelectedChange[(separator + 3)..], _lastStatus.ActiveOperation, CancellationToken.None);
        if (!document.IsSuccess || document.Value is null) { StatusMessage = document.Failure?.Message ?? "Could not open the conflict."; return; }
        ConflictDocument = document.Value;
        ConflictPath = ConflictDocument.Path;
        ConflictBase = ConflictDocument.Base ?? string.Empty;
        ConflictCurrent = ConflictDocument.Current ?? string.Empty;
        ConflictIncoming = ConflictDocument.Incoming ?? string.Empty;
        (ConflictCurrentLabel, ConflictIncomingLabel) = ConflictLabels(ConflictDocument.Operation);
        ConflictResult = ConflictDocument.Result;
        RefreshConflictBlocks();
        SetView("Conflict resolution");
        StatusMessage = "Review the complete result before marking this file resolved.";
    }

    [RelayCommand] private void AcceptCurrent() => ConflictResult = ConflictCurrent;
    [RelayCommand] private void AcceptIncoming() => ConflictResult = ConflictIncoming;
    [RelayCommand] private void AcceptBothCurrentFirst() => ConflictResult = CombineConflictText(ConflictCurrent, ConflictIncoming);
    [RelayCommand] private void AcceptBothIncomingFirst() => ConflictResult = CombineConflictText(ConflictIncoming, ConflictCurrent);

    [RelayCommand] private void AcceptSelectedConflictCurrent() => ReplaceSelectedConflictBlock(static block => block.Current, "current");
    [RelayCommand] private void AcceptSelectedConflictIncoming() => ReplaceSelectedConflictBlock(static block => block.Incoming, "incoming");
    [RelayCommand] private void AcceptSelectedConflictBothCurrentFirst() => ReplaceSelectedConflictBlock(static block => CombineConflictText(block.Current, block.Incoming), "both versions with current first");
    [RelayCommand] private void AcceptSelectedConflictBothIncomingFirst() => ReplaceSelectedConflictBlock(static block => CombineConflictText(block.Incoming, block.Current), "both versions with incoming first");

    [RelayCommand]
    private async Task SaveConflictAsync()
    {
        if (!EnsureRepository() || ConflictDocument is null) { StatusMessage = "Open a conflict first."; return; }
        var result = await _conflicts.SaveResultAsync(_repository!, ConflictDocument, ConflictResult, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Saved the conflict result. Mark it resolved after review." : result.Failure?.Message ?? "Could not save the conflict result.";
    }

    [RelayCommand]
    private async Task OpenConflictInExternalEditorAsync()
    {
        if (!EnsureRepository() || ConflictDocument is null) { StatusMessage = "Open a conflict first."; return; }
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_repository!.Path));
        var filePath = Path.GetFullPath(Path.Combine(root, ConflictDocument.Path));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) || root.EndsWith(Path.AltDirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!filePath.StartsWith(prefix, comparison)) { StatusMessage = "The conflict file is outside the selected repository."; return; }
        var current = root;
        foreach (var segment in ConflictDocument.Path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                StatusMessage = "The conflict file cannot be opened through a symbolic link or reparse point.";
                return;
            }
        }
        var result = await _externalTools.OpenFileAsync(filePath, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Opened the conflict in the external editor." : result.Failure?.Message ?? "Could not open the conflict in an external editor.";
    }

    [RelayCommand]
    private async Task MarkConflictResolvedAsync()
    {
        if (!EnsureRepository() || ConflictDocument is null) { StatusMessage = "Open a conflict first."; return; }
        var result = await _conflicts.MarkResolvedAsync(_repository!, ConflictDocument.Path, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Marked the file resolved." : result.Failure?.Message ?? "Could not mark the file resolved.";
        if (result.IsSuccess) await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task ContinueConflictAsync()
    {
        if (!EnsureRepository() || ConflictDocument is null) { StatusMessage = "Open a conflict first."; return; }
        var result = await _conflicts.ContinueAsync(_repository!, ConflictDocument.Operation, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Continued the Git operation." : result.Failure?.Message ?? "Git could not continue the operation.";
        if (result.IsSuccess) { await RefreshChangesAsync(); SetView("Changes"); }
    }

    [RelayCommand]
    private async Task AbortConflictAsync()
    {
        if (!EnsureRepository() || ConflictDocument is null) { StatusMessage = "Open a conflict first."; return; }
        var result = await _conflicts.AbortAsync(_repository!, ConflictDocument.Operation, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Aborted the Git operation." : result.Failure?.Message ?? "Git could not abort the operation.";
        if (result.IsSuccess) { await RefreshChangesAsync(); SetView("Changes"); }
    }

    [RelayCommand]
    private async Task ShowHistoryAsync()
    {
        SetView("History");
        if (!EnsureRepository()) return;
        HistorySkip = 0;
        await LoadHistoryAsync();
    }

    [RelayCommand]
    private async Task LoadHistoryAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _history.GetPageAsync(_repository!, string.IsNullOrWhiteSpace(HistoryRevision) ? "HEAD" : HistoryRevision.Trim(), HistorySkip, 75, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? "Could not load history."; return; }
        _historyPage = result.Value;
        ApplyHistoryFilter();
        HistorySummary = $"Page starting at {HistorySkip} · {_historyPage.Count} commit(s) loaded.";
        StatusMessage = $"Loaded {Commits.Count} commit(s) from {HistoryRevision}.";
    }

    [RelayCommand]
    private async Task NextHistoryPageAsync()
    {
        if (_historyPage.Count == 0) return;
        HistorySkip += 75;
        await LoadHistoryAsync();
    }

    [RelayCommand]
    private async Task PreviousHistoryPageAsync()
    {
        if (HistorySkip == 0) return;
        HistorySkip = Math.Max(0, HistorySkip - 75);
        await LoadHistoryAsync();
    }

    partial void OnHistorySearchChanged(string value) => ApplyHistoryFilter();

    private void ApplyHistoryFilter()
    {
        var query = HistorySearch.Trim();
        var matches = string.IsNullOrEmpty(query)
            ? _historyPage
            : _historyPage.Where(item => item.Subject.Contains(query, StringComparison.OrdinalIgnoreCase) || item.AuthorName.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Hash.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Replace(Commits, matches);
    }

    [RelayCommand]
    private async Task ShowBranchesAsync()
    {
        SetView("Branches");
        await RefreshBranchPresetsAsync();
        await RefreshBranchesAndRemotesAsync();
    }

    [RelayCommand]
    private async Task CreateBranchAsync()
    {
        if (!EnsureRepository()) return;
        var result = await _workflows.CreateBranchAsync(_repository!, NewBranchName, null, CancellationToken.None);
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not create the branch."; return; }
        NewBranchName = string.Empty;
        await RefreshBranchesAndRemotesAsync();
        StatusMessage = $"Created branch {result.Value!.ShortName}.";
    }

    [RelayCommand]
    private void GenerateBranchName()
    {
        if (SelectedBranchPreset is null) { StatusMessage = "Select a branch preset first."; return; }
        var generated = _branchNameFormatter.Format(SelectedBranchPreset.Prefix, BranchTicket, BranchDescription);
        if (generated is null) { StatusMessage = "Provide a valid branch description, optional ticket and supported separator."; return; }
        NewBranchName = generated;
        StatusMessage = $"Generated branch name {generated}. Review it before creating the branch.";
    }

    [RelayCommand]
    private async Task AddCustomBranchPresetAsync()
    {
        var result = await _branchPresets.AddCustomAsync(CustomBranchPreset, CancellationToken.None);
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not add the branch preset."; return; }
        CustomBranchPreset = string.Empty;
        await RefreshBranchPresetsAsync(includeDisabled: true);
        StatusMessage = $"Added branch preset {result.Value!.DisplayName}.";
    }

    [RelayCommand]
    private async Task ToggleSelectedBranchPresetAsync()
    {
        if (SelectedBranchPreset is null) { StatusMessage = "Select a branch preset first."; return; }
        await _branchPresets.SetEnabledAsync(SelectedBranchPreset, !SelectedBranchPreset.IsEnabled, CancellationToken.None);
        await RefreshBranchPresetsAsync(includeDisabled: true);
        StatusMessage = "Updated branch preset activation.";
    }

    [RelayCommand]
    private async Task DeleteSelectedBranchPresetAsync()
    {
        if (SelectedBranchPreset is null) { StatusMessage = "Select a custom branch preset first."; return; }
        if (!ConfirmBranchPresetDeletion) { StatusMessage = "Confirm custom branch-preset deletion first."; return; }
        var result = await _branchPresets.DeleteCustomAsync(SelectedBranchPreset, CancellationToken.None);
        ConfirmBranchPresetDeletion = false;
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not delete the branch preset."; return; }
        await RefreshBranchPresetsAsync(includeDisabled: true);
        StatusMessage = result.Value!;
    }

    [RelayCommand]
    private async Task CheckoutSelectedBranchAsync()
    {
        if (!EnsureRepository() || SelectedBranch is null) { StatusMessage = "Select a local branch first."; return; }
        if (SelectedBranch.IsRemote) { StatusMessage = "Create a local branch from a remote branch before switching."; return; }
        var result = SaveChangesBeforeSwitch
            ? await _workflows.CheckoutWithTemporarySaveAsync(_repository!, SelectedBranch.ShortName, $"Before switching to {SelectedBranch.ShortName}", CancellationToken.None)
            : await _workflows.CheckoutBranchAsync(_repository!, SelectedBranch.ShortName, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Switched to {SelectedBranch.ShortName}." : result.Failure?.Message ?? "Could not switch branches.";
        SaveChangesBeforeSwitch = false;
        if (result.IsSuccess) { await RefreshChangesAsync(); await RefreshBranchesAndRemotesAsync(); }
    }

    [RelayCommand]
    private async Task DeleteSelectedBranchAsync()
    {
        if (!EnsureRepository() || SelectedBranch is null || SelectedBranch.IsRemote) { StatusMessage = "Select a local branch to delete."; return; }
        if (SelectedBranch.IsCurrent) { StatusMessage = "Switch away from the current branch before deleting it."; return; }
        if (!ConfirmBranchDeletion) { StatusMessage = $"Confirm deletion of local branch {SelectedBranch.ShortName} before continuing."; return; }
        var result = await _workflows.DeleteBranchAsync(_repository!, SelectedBranch.ShortName, false, CancellationToken.None);
        ConfirmBranchDeletion = false;
        StatusMessage = result.IsSuccess ? $"Deleted local branch {SelectedBranch.ShortName}." : result.Failure?.Message ?? "Could not delete the branch.";
        if (result.IsSuccess) await RefreshBranchesAndRemotesAsync();
    }

    [RelayCommand]
    private async Task RenameSelectedBranchAsync()
    {
        if (!EnsureRepository() || SelectedBranch is null || SelectedBranch.IsRemote) { StatusMessage = "Select a local branch to rename."; return; }
        var result = await _workflows.RenameBranchAsync(_repository!, SelectedBranch.ShortName, NewBranchName, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Renamed {SelectedBranch.ShortName} to {NewBranchName}." : result.Failure?.Message ?? "Could not rename the branch.";
        if (result.IsSuccess) { NewBranchName = string.Empty; await RefreshBranchesAndRemotesAsync(); }
    }

    [RelayCommand]
    private async Task PublishSelectedBranchAsync()
    {
        if (!EnsureRepository() || SelectedBranch is null || SelectedBranch.IsRemote || SelectedRemote is null) { StatusMessage = "Select a local branch and a remote before publishing."; return; }
        var result = await _workflows.PublishBranchAsync(_repository!, SelectedRemote.Name, SelectedBranch.ShortName, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Published {SelectedBranch.ShortName} to {SelectedRemote.Name}." : result.Failure?.Message ?? "Could not publish the branch.";
        if (result.IsSuccess) await RefreshBranchesAndRemotesAsync();
    }

    [RelayCommand]
    private async Task DeleteRemoteBranchAsync()
    {
        if (!EnsureRepository() || SelectedRemote is null) { StatusMessage = "Select a remote first."; return; }
        if (!ConfirmRemoteBranchDeletion) { StatusMessage = $"Confirm deletion of remote branch {RemoteBranchName}."; return; }
        var result = await _workflows.DeleteRemoteBranchAsync(_repository!, SelectedRemote.Name, RemoteBranchName, CancellationToken.None);
        ConfirmRemoteBranchDeletion = false;
        StatusMessage = result.IsSuccess ? $"Deleted {RemoteBranchName} from {SelectedRemote.Name}." : result.Failure?.Message ?? "Could not delete the remote branch.";
        if (result.IsSuccess) { RemoteBranchName = string.Empty; await RefreshBranchesAndRemotesAsync(); }
    }

    partial void OnSelectedRemoteChanged(Remote? value)
    {
        if (value is null) return;
        RemoteName = value.Name;
        RemoteFetchUrl = value.FetchUrl;
        RemotePushUrl = value.PushUrl;
    }

    [RelayCommand]
    private async Task SaveRemoteAsync()
    {
        if (!EnsureRepository()) return;
        var exists = Remotes.Any(item => item.Name == RemoteName);
        var result = exists
            ? await _workflows.UpdateRemoteAsync(_repository!, RemoteName, RemoteFetchUrl, string.IsNullOrWhiteSpace(RemotePushUrl) ? null : RemotePushUrl, CancellationToken.None)
            : await _workflows.AddRemoteAsync(_repository!, RemoteName, RemoteFetchUrl, string.IsNullOrWhiteSpace(RemotePushUrl) ? null : RemotePushUrl, CancellationToken.None);
        StatusMessage = result.IsSuccess ? (exists ? "Updated remote URLs." : "Added remote.") : result.Failure?.Message ?? "Could not save the remote.";
        if (result.IsSuccess) await RefreshBranchesAndRemotesAsync();
    }

    [RelayCommand]
    private async Task RenameSelectedRemoteAsync()
    {
        if (!EnsureRepository() || SelectedRemote is null) { StatusMessage = "Select a remote first."; return; }
        var oldName = SelectedRemote.Name;
        var result = await _workflows.RenameRemoteAsync(_repository!, oldName, RemoteRenameTarget, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Renamed remote {oldName} to {RemoteRenameTarget}." : result.Failure?.Message ?? "Could not rename the remote.";
        if (result.IsSuccess) { RemoteRenameTarget = string.Empty; await RefreshBranchesAndRemotesAsync(); }
    }

    [RelayCommand]
    private async Task TestSelectedRemoteAsync()
    {
        if (!EnsureRepository() || SelectedRemote is null) { StatusMessage = "Select a remote first."; return; }
        var result = await _workflows.TestRemoteAsync(_repository!, SelectedRemote.Name, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Connection to {SelectedRemote.Name} succeeded." : result.Failure?.Message ?? "Remote connection failed.";
    }

    [RelayCommand]
    private async Task RemoveSelectedRemoteAsync()
    {
        if (!EnsureRepository() || SelectedRemote is null) { StatusMessage = "Select a remote first."; return; }
        if (!ConfirmRemoteRemoval) { StatusMessage = $"Confirm removal of remote {SelectedRemote.Name} before continuing."; return; }
        var name = SelectedRemote.Name;
        var result = await _workflows.RemoveRemoteAsync(_repository!, name, CancellationToken.None);
        ConfirmRemoteRemoval = false;
        StatusMessage = result.IsSuccess ? $"Removed remote {name}." : result.Failure?.Message ?? "Could not remove the remote.";
        if (result.IsSuccess) await RefreshBranchesAndRemotesAsync();
    }

    [RelayCommand]
    private void ShowCompare()
    {
        SetView("Compare");
        if (Branches.Count >= 2)
        {
            BaseBranch = Branches.FirstOrDefault(branch => branch.IsCurrent)?.ShortName ?? Branches[0].ShortName;
            SourceBranch = Branches.FirstOrDefault(branch => !branch.IsRemote && !branch.IsCurrent)?.ShortName ?? Branches[1].ShortName;
        }
    }

    [RelayCommand]
    private async Task CompareBranchesAsync()
    {
        if (!EnsureRepository()) return;
        var comparison = await _workflows.CompareBranchesAsync(_repository!, BaseBranch, SourceBranch, CancellationToken.None);
        if (!comparison.IsSuccess || comparison.Value is null) { StatusMessage = comparison.Failure?.Message ?? "Could not compare branches."; return; }
        var value = comparison.Value;
        ComparisonSummary = $"Merge base {value.MergeBase[..Math.Min(12, value.MergeBase.Length)]} · {value.SourceOnlyCommits} source-only commit(s) · {value.BaseOnlyCommits} base-only commit(s)";
        Replace(SourceComparisonCommits, value.SourceOnlyPage);
        Replace(BaseComparisonCommits, value.BaseOnlyPage);
        Replace(ComparisonFiles, value.Files);
        SelectedComparisonFile = null;
        if (value.IsTruncated) ComparisonSummary += " · showing the first 75 exclusive commits per side";
        if (value.FilesTruncated) ComparisonSummary += " · showing up to 500 changed files";
        StatusMessage = $"Compared {value.SourceBranch} onto {value.BaseBranch}.";
    }

    [RelayCommand]
    private async Task ShowComparisonDiffAsync()
    {
        if (!EnsureRepository() || SelectedComparisonFile is null)
        {
            StatusMessage = "Select a changed comparison file first.";
            return;
        }

        var result = await _workflows.GetComparisonFileDiffAsync(_repository!, BaseBranch, SourceBranch, SelectedComparisonFile.Path, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusMessage = result.Failure?.Message ?? "Could not load the selected comparison diff.";
            return;
        }

        ShowDiff(result.Value, SelectedComparisonFile.DisplayPath);
    }

    [RelayCommand]
    private async Task MergeComparedBranchAsync()
    {
        if (!EnsureRepository()) return;
        await RefreshChangesAsync();
        if (_lastStatus is null || !_lastStatus.IsClean) { StatusMessage = "Commit, discard, or save working-tree changes before merging."; return; }
        if (!string.Equals(_lastStatus.CurrentBranch, BaseBranch, StringComparison.Ordinal)) { StatusMessage = $"Switch to base branch {BaseBranch} before merging {SourceBranch}."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _workflows.MergeAsync(_repository!, SourceBranch, "no-ff", token, progress);
            StatusMessage = result.IsSuccess ? $"Merged {SourceBranch} into the current branch." : result.Failure?.Message ?? "Merge needs attention; open conflicted files to resolve it.";
            await RefreshChangesAsync();
            await RefreshBranchesAndRemotesAsync();
        }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task RebaseOntoBaseBranchAsync()
    {
        if (!EnsureRepository()) return;
        if (!ConfirmHistoryRewrite) { StatusMessage = $"Confirm the rebase of the current branch onto {BaseBranch}. This rewrites local commit hashes."; return; }
        await RefreshChangesAsync();
        if (_lastStatus is null || !_lastStatus.IsClean) { StatusMessage = "Commit, discard, or save working-tree changes before rebasing."; return; }
        if (!string.Equals(_lastStatus.CurrentBranch, SourceBranch, StringComparison.Ordinal)) { StatusMessage = $"Switch to source branch {SourceBranch} before rebasing it onto {BaseBranch}."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _workflows.RebaseAsync(_repository!, BaseBranch, token, progress);
            ConfirmHistoryRewrite = false;
            StatusMessage = result.IsSuccess ? $"Rebased the current branch onto {BaseBranch}. Review before force-with-lease push." : result.Failure?.Message ?? "Rebase needs attention; open conflicted files to resolve it.";
            await RefreshChangesAsync();
            await RefreshBranchesAndRemotesAsync();
        }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task OpenPullRequestAsync()
    {
        if (SelectedRemote is null || !_providers.TryParse(SelectedRemote.FetchUrl, out var address) || address is null)
        {
            StatusMessage = "Select a recognized remote before opening a pull or merge request.";
            return;
        }
        var link = _providers.BuildPullRequestLink(address, BaseBranch, SourceBranch);
        if (link?.CreateUri is null) { StatusMessage = "This provider has no generic pull-request creation URL."; return; }
        var result = await _navigation.OpenUriAsync(link.CreateUri, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Opened {link.Provider} pull-request creation." : result.Failure?.Message ?? "Could not open the provider link.";
    }

    [RelayCommand]
    private async Task ShowTemporarySavesAsync()
    {
        SetView("Temporary saves");
        if (!EnsureRepository()) return;
        var result = await _workflows.GetTemporarySavesAsync(_repository!, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? "Could not load temporary saves."; return; }
        Replace(TemporarySaves, result.Value.Where(item => item.State != TemporarySaveState.Missing));
        StatusMessage = $"Loaded {TemporarySaves.Count} managed temporary save(s).";
    }

    [RelayCommand]
    private async Task CreateTemporarySaveAsync()
    {
        if (!EnsureRepository()) return;
        var save = await _workflows.CreateTemporarySaveAsync(_repository!, "Created from GitCore Desktop", true, CancellationToken.None);
        StatusMessage = save.IsSuccess ? "Created a temporary save including untracked files." : save.Failure?.Message ?? "Could not create a temporary save.";
        if (save.IsSuccess) await ShowTemporarySavesAsync();
    }

    [RelayCommand]
    private async Task RestoreSelectedTemporarySaveAsync()
    {
        if (!EnsureRepository() || SelectedTemporarySave is null) { StatusMessage = "Select a temporary save first."; return; }
        var restore = await _workflows.RestoreTemporarySaveAsync(_repository!, SelectedTemporarySave, true, CancellationToken.None);
        StatusMessage = restore.IsSuccess ? "Restored and removed the temporary save." : restore.Failure?.Message ?? "Could not restore the temporary save.";
        await ShowTemporarySavesAsync();
        await RefreshChangesAsync();
    }

    [RelayCommand]
    private async Task DeleteSelectedTemporarySaveAsync()
    {
        if (!EnsureRepository() || SelectedTemporarySave is null) { StatusMessage = "Select a temporary save first."; return; }
        if (!ConfirmTemporarySaveDeletion) { StatusMessage = $"Confirm deletion of temporary save {SelectedTemporarySave.Description}."; return; }
        var result = await _workflows.DeleteTemporarySaveAsync(_repository!, SelectedTemporarySave, CancellationToken.None);
        ConfirmTemporarySaveDeletion = false;
        StatusMessage = result.IsSuccess ? "Deleted the temporary save." : result.Failure?.Message ?? "Could not delete the temporary save.";
        if (result.IsSuccess) await ShowTemporarySavesAsync();
    }

    [RelayCommand]
    private async Task ShowExploreAsync()
    {
        var uri = new Uri("https://core-utils.dev/gallery", UriKind.Absolute);
        var result = await _navigation.OpenUriAsync(uri, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Opened Core Utils gallery in your browser." : result.Failure?.Message ?? "Could not open the Core Utils gallery.";
    }

    [RelayCommand]
    private async Task ShowRecoveryAsync()
    {
        SetView("Recovery");
        if (!EnsureRepository()) return;
        var result = await _workflows.GetRecoveryPointsAsync(_repository!, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? "Could not load recovery points."; return; }
        Replace(RecoveryPoints, result.Value);
        var reflog = await _workflows.GetReflogAsync(_repository!, 50, CancellationToken.None);
        if (reflog.IsSuccess && reflog.Value is not null) Replace(ReflogEntries, reflog.Value);
        Replace(RecentOperations, await _store.GetOperationLogAsync(_repository!.Id, CancellationToken.None));
        StatusMessage = $"Loaded {RecoveryPoints.Count} recovery point(s) and {RecentOperations.Count} recent operation(s).";
    }

    [RelayCommand]
    private async Task RestoreSelectedRecoveryPointAsync()
    {
        if (!EnsureRepository() || SelectedRecoveryPoint is null) { StatusMessage = "Select a recovery point first."; return; }
        if (!ConfirmRecoveryRestore) { StatusMessage = $"Confirm restoring {SelectedRecoveryPoint.RecoveryRef}. Current working-tree content will be discarded."; return; }
        var result = await _workflows.RestoreRecoveryPointAsync(_repository!, SelectedRecoveryPoint, CancellationToken.None);
        ConfirmRecoveryRestore = false;
        StatusMessage = result.IsSuccess ? "Restored the selected recovery point and created a new safety point." : result.Failure?.Message ?? "Could not restore the recovery point.";
        if (result.IsSuccess) { await RefreshChangesAsync(); await ShowRecoveryAsync(); }
    }

    [RelayCommand]
    private async Task ShowSettingsAsync()
    {
        SetView("Settings");
        MemoryMode = await _store.GetMemoryModeAsync(CancellationToken.None);
        await RefreshIdentitiesAsync();
        Replace(ExternalEditors, _externalTools.GetAvailableEditors());
        await RefreshBranchPresetsAsync(includeDisabled: true);
        await RefreshMemoryAsync();
        StatusMessage = "Settings are stored locally; GitCore Desktop never changes global Git identity automatically.";
    }

    [RelayCommand]
    private async Task SaveIdentityRuleAsync()
    {
        if (SelectedGitIdentity is null) { StatusMessage = "Select a Git identity before creating a rule."; return; }
        if (string.IsNullOrWhiteSpace(IdentityRuleHost) && string.IsNullOrWhiteSpace(IdentityRuleOwner) && string.IsNullOrWhiteSpace(IdentityRuleRepositoryName) && string.IsNullOrWhiteSpace(IdentityRuleLocalPathPrefix)) { StatusMessage = "Provide at least one host, owner, repository or local-path criterion."; return; }
        if (IdentityRulePriority is < -100 or > 100) { StatusMessage = "Rule priority must be between -100 and 100."; return; }
        var rule = new RepositoryIdentityRule(Guid.NewGuid(), SelectedGitIdentity.Id, NullIfWhiteSpace(IdentityRuleHost), NullIfWhiteSpace(IdentityRuleOwner), NullIfWhiteSpace(IdentityRuleRepositoryName), NullIfWhiteSpace(IdentityRuleLocalPathPrefix), IdentityRulePriority);
        await _store.SaveRepositoryIdentityRuleAsync(rule, CancellationToken.None);
        IdentityRuleHost = IdentityRuleOwner = IdentityRuleRepositoryName = IdentityRuleLocalPathPrefix = string.Empty;
        IdentityRulePriority = 0;
        await RefreshIdentitiesAsync();
        StatusMessage = "Saved the local identity-selection rule.";
    }

    [RelayCommand]
    private async Task DeleteSelectedIdentityRuleAsync()
    {
        if (SelectedIdentityRule is null) { StatusMessage = "Select an identity rule first."; return; }
        if (!ConfirmIdentityRuleDeletion) { StatusMessage = "Confirm identity-rule deletion first."; return; }
        await _store.DeleteRepositoryIdentityRuleAsync(SelectedIdentityRule.Id, CancellationToken.None);
        ConfirmIdentityRuleDeletion = false;
        await RefreshIdentitiesAsync();
        StatusMessage = "Deleted the local identity-selection rule.";
    }

    [RelayCommand]
    private async Task ShowGitIgnoreAsync()
    {
        SetView("Git ignore");
        Replace(GitIgnoreTemplates, await _gitIgnoreTemplates.GetTemplatesAsync(CancellationToken.None));
        GitIgnoreTemplateNames = string.Join(", ", GitIgnoreTemplates.Select(static template => template.Name));
        StatusMessage = "Choose one or more comma-separated template names, then apply them to the active repository.";
    }

    [RelayCommand]
    private async Task RefreshGitIgnoreTemplatesAsync()
    {
        var result = await _gitIgnoreTemplates.RefreshAsync(CancellationToken.None);
        if (!result.IsSuccess) { StatusMessage = result.Failure?.Message ?? "Could not refresh Git ignore templates."; return; }
        Replace(GitIgnoreTemplates, await _gitIgnoreTemplates.GetTemplatesAsync(CancellationToken.None));
        StatusMessage = result.Value == 0 ? "No remote Git ignore templates are configured; bundled templates remain available offline." : $"Refreshed {result.Value} Git ignore template(s) and verified their checksums.";
    }

    [RelayCommand]
    private async Task ApplyGitIgnoreAsync()
    {
        if (!EnsureRepository()) return;
        var names = GitIgnoreTemplateNames.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var additional = GitIgnoreAdditionalLines.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = await _gitIgnoreTemplates.ApplyAsync(_repository!.Path, names, additional, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Updated {Path.GetFileName(result.Value!)} without removing existing ignore rules." : result.Failure?.Message ?? "Could not update .gitignore.";
    }

    [RelayCommand]
    private async Task CreateIdentityAsync()
    {
        if (string.IsNullOrWhiteSpace(IdentityName) || string.IsNullOrWhiteSpace(IdentityUserName) || string.IsNullOrWhiteSpace(IdentityEmail) || IdentityEmail.Contains('\n'))
        {
            StatusMessage = "Provide a profile name, Git name and valid email.";
            return;
        }
        var identity = new GitIdentity(Guid.NewGuid(), IdentityName.Trim(), IdentityUserName.Trim(), IdentityEmail.Trim(), string.IsNullOrWhiteSpace(SshHost) ? null : SshHost.Trim());
        await _store.SaveGitIdentityAsync(identity, CancellationToken.None);
        var createdSshIdentity = !string.IsNullOrWhiteSpace(SshAlias);
        if (createdSshIdentity)
        {
            var ssh = await _sshKeys.GenerateEd25519Async(identity, SshHost.Trim(), 22, SshUser.Trim(), SshAlias.Trim(), string.IsNullOrEmpty(SshPassphrase) ? null : SshPassphrase, CancellationToken.None);
            SshPassphrase = string.Empty;
            if (!ssh.IsSuccess || ssh.Value is null) { StatusMessage = ssh.Failure?.Message ?? "Could not generate the SSH key."; return; }
            await _store.SaveSshIdentityAsync(ssh.Value, CancellationToken.None);
            var allSsh = await _store.GetSshIdentitiesAsync(CancellationToken.None);
            var configuration = await _sshKeys.WriteConfigurationAsync(allSsh, CancellationToken.None);
            if (!configuration.IsSuccess) { StatusMessage = configuration.Failure?.Message ?? "The SSH key was created but its configuration could not be written."; return; }
        }
        IdentityName = IdentityUserName = IdentityEmail = SshAlias = string.Empty;
        await RefreshIdentitiesAsync();
        StatusMessage = createdSshIdentity ? "Created the local Git identity and its independent SSH configuration." : "Created the local Git identity.";
    }

    [RelayCommand]
    private async Task ImportSshIdentityAsync()
    {
        if (SelectedGitIdentity is null) { StatusMessage = "Select the Git identity that owns this SSH key first."; return; }
        if (!TryBeginOperation(out var token, out _)) return;
        try
        {
            OperationProgressText = "Importing SSH key…";
            var imported = await _sshKeys.ImportPrivateKeyAsync(SelectedGitIdentity, SshPrivateKeyImportPath.Trim(), SshHost.Trim(), 22, SshUser.Trim(), SshAlias.Trim(), string.IsNullOrEmpty(SshPassphrase) ? null : SshPassphrase, token);
            SshPassphrase = string.Empty;
            if (!imported.IsSuccess || imported.Value is null) { StatusMessage = imported.Failure?.Message ?? "Could not import the SSH private key."; return; }
            await _store.SaveSshIdentityAsync(imported.Value, token);
            var configuration = await _sshKeys.WriteConfigurationAsync(await _store.GetSshIdentitiesAsync(token), token);
            if (!configuration.IsSuccess) { StatusMessage = configuration.Failure?.Message ?? "The key was imported but its SSH configuration could not be written."; return; }
            SshPrivateKeyImportPath = SshAlias = string.Empty;
            await RefreshIdentitiesAsync();
            StatusMessage = "Imported the private key into GitCore Desktop's isolated SSH storage.";
        }
        catch (OperationCanceledException) { StatusMessage = "SSH key import was cancelled."; }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task TestSelectedSshIdentityAsync()
    {
        if (SelectedSshIdentity is null) { StatusMessage = "Select an SSH identity first."; return; }
        if (!TryBeginOperation(out var token, out _)) return;
        try
        {
            OperationProgressText = "Testing SSH authentication…";
            var configuration = await _sshKeys.WriteConfigurationAsync(await _store.GetSshIdentitiesAsync(token), token);
            if (!configuration.IsSuccess) { StatusMessage = configuration.Failure?.Message ?? "Could not prepare the SSH configuration."; return; }
            var result = await _sshKeys.TestConnectionAsync(SelectedSshIdentity, token);
            StatusMessage = result.IsSuccess ? result.Value! : result.Failure?.Message ?? "SSH connection test failed.";
        }
        catch (OperationCanceledException) { StatusMessage = "SSH connection test was cancelled."; }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task DeleteSelectedSshIdentityAsync()
    {
        if (SelectedSshIdentity is null) { StatusMessage = "Select an SSH identity first."; return; }
        if (!ConfirmSshIdentityDeletion) { StatusMessage = "Confirm permanent deletion of the selected SSH key first."; return; }
        if (!TryBeginOperation(out var token, out _)) return;
        try
        {
            var identity = SelectedSshIdentity;
            OperationProgressText = "Deleting local SSH key…";
            var deleted = await _sshKeys.DeleteIdentityAsync(identity, token);
            if (!deleted.IsSuccess) { StatusMessage = deleted.Failure?.Message ?? "Could not delete the local SSH key."; return; }
            await _store.DeleteSshIdentityAsync(identity.Id, token);
            var configuration = await _sshKeys.WriteConfigurationAsync(await _store.GetSshIdentitiesAsync(token), token);
            ConfirmSshIdentityDeletion = false;
            await RefreshIdentitiesAsync();
            StatusMessage = configuration.IsSuccess ? deleted.Value! : "Deleted the local SSH key, but the isolated SSH configuration could not be refreshed.";
        }
        catch (OperationCanceledException) { StatusMessage = "SSH key deletion was cancelled."; }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task OpenSelectedSshProviderSetupAsync()
    {
        if (SelectedSshIdentity is null) { StatusMessage = "Select an SSH identity first."; return; }
        var address = new RemoteAddress("https", SelectedSshIdentity.Host, SelectedSshIdentity.Port is 22 ? null : SelectedSshIdentity.Port, "identity", "setup", null, SelectedSshIdentity.Host);
        var uri = _providers.BuildSshSetupUri(address);
        if (uri is null) { StatusMessage = "This provider does not expose a known SSH-key settings URL."; return; }
        var result = await _navigation.OpenUriAsync(uri, CancellationToken.None);
        StatusMessage = result.IsSuccess ? "Opened the provider SSH-key settings page." : result.Failure?.Message ?? "Could not open the provider SSH-key settings page.";
    }

    [RelayCommand]
    private async Task ApplySelectedIdentityAsync()
    {
        if (!EnsureRepository() || SelectedGitIdentity is null) { StatusMessage = "Select a Git identity first."; return; }
        var sshIdentities = await _store.GetSshIdentitiesAsync(CancellationToken.None);
        var configuration = sshIdentities.Any(item => item.GitIdentityId == SelectedGitIdentity.Id)
            ? await _sshKeys.WriteConfigurationAsync(sshIdentities, CancellationToken.None)
            : OperationResult<string>.Success(string.Empty);
        if (!configuration.IsSuccess) { StatusMessage = configuration.Failure?.Message ?? "Could not prepare the SSH configuration."; return; }
        var result = await _configuration.ApplyIdentityAsync(_repository!, SelectedGitIdentity, string.IsNullOrEmpty(configuration.Value) ? null : configuration.Value, CancellationToken.None);
        StatusMessage = result.IsSuccess ? $"Applied {SelectedGitIdentity.Name} to this repository only." : result.Failure?.Message ?? "Could not apply the identity.";
    }

    [RelayCommand]
    private async Task ApplyMemoryModeAsync()
    {
        await _store.SaveMemoryModeAsync(MemoryMode, CancellationToken.None);
        var usage = await _store.TrimCommitCacheAsync(CommitCacheBudget(MemoryMode), CancellationToken.None);
        var diffUsage = await _store.TrimDiffCacheAsync(DiffCacheBudget(MemoryMode), CancellationToken.None);
        await _store.TrimBranchComparisonCacheAsync(ComparisonCacheBudget(MemoryMode), CancellationToken.None);
        var comparisonUsage = await _store.GetBranchComparisonCacheUsageAsync(CancellationToken.None);
        StatusMessage = $"Applied {MemoryMode} mode. History cache: {usage.Pages} page(s), {FormatBytes(usage.Bytes)}; diff cache: {diffUsage.Chunks} chunk(s), {FormatBytes(diffUsage.Bytes)}; comparisons: {comparisonUsage.Entries}, {FormatBytes(comparisonUsage.Bytes)}.";
        await RefreshMemoryAsync();
    }

    [RelayCommand]
    private async Task OptimizeMemoryAsync()
    {
        var before = _memoryMonitor.Capture();
        DisplayedDiff = null;
        DiffVerticalOffset = 0;
        DiffMaximumOffset = 0;
        Commits.Clear();
        var usage = await _store.TrimCommitCacheAsync(CommitCacheBudget(MemoryMode.ReducedMemory), CancellationToken.None);
        var diffUsage = await _store.TrimDiffCacheAsync(DiffCacheBudget(MemoryMode.ReducedMemory), CancellationToken.None);
        await _store.TrimBranchComparisonCacheAsync(ComparisonCacheBudget(MemoryMode.ReducedMemory), CancellationToken.None);
        var comparisonUsage = await _store.GetBranchComparisonCacheUsageAsync(CancellationToken.None);
        MemoryMode = MemoryMode.ReducedMemory;
        await _store.SaveMemoryModeAsync(MemoryMode, CancellationToken.None);
        if (before.AttributableBytes >= 300_000_000)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        var after = _memoryMonitor.Capture();
        MemoryUsage = DescribeMemory(after, usage, diffUsage, comparisonUsage);
        IsMemoryAlertVisible = false;
        StatusMessage = $"Released inactive UI data and trimmed history/diff/comparison caches to {FormatBytes(usage.Bytes)} / {FormatBytes(diffUsage.Bytes)} / {FormatBytes(comparisonUsage.Bytes)}.";
    }

    [RelayCommand]
    private async Task FetchAsync()
    {
        if (!EnsureRepository()) return;
        await RefreshBranchesAndRemotesAsync();
        var remote = Remotes.FirstOrDefault(item => item.IsPrimary) ?? Remotes.FirstOrDefault();
        if (remote is null) { StatusMessage = "This repository has no remote to fetch."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _workflows.FetchAsync(_repository!, remote.Name, true, token, progress);
            StatusMessage = result.IsSuccess ? $"Fetched {remote.Name} and pruned stale refs." : result.Failure?.Message ?? "Fetch failed.";
            if (result.IsSuccess) { await RefreshChangesAsync(); await RefreshBranchesAndRemotesAsync(); }
        }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task PullAsync()
    {
        if (!EnsureRepository()) return;
        if (PullPreview is null || !string.Equals(PullPreview.Strategy, PullStrategy, StringComparison.Ordinal)) { StatusMessage = "Preview this pull after selecting its strategy before continuing."; return; }
        if (!ConfirmPull) { StatusMessage = "Confirm the reviewed pull preview before continuing."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _workflows.PullAsync(_repository!, PullStrategy, token, progress);
            StatusMessage = result.IsSuccess ? $"Pulled using {PullStrategy}." : result.Failure?.Message ?? "Pull failed.";
            if (result.IsSuccess) { PullPreview = null; ConfirmPull = false; await RefreshChangesAsync(); }
        }
        finally { EndOperation(); }
    }

    [RelayCommand]
    private async Task PreviewPullAsync()
    {
        if (!EnsureRepository()) return;
        var preview = await _workflows.GetPullPreviewAsync(_repository!, PullStrategy, CancellationToken.None);
        if (!preview.IsSuccess || preview.Value is null) { StatusMessage = preview.Failure?.Message ?? "Could not preview the pull."; return; }
        PullPreview = preview.Value;
        ConfirmPull = false;
        PullPreviewSummary = $"{preview.Value.Upstream} · ↑{preview.Value.Ahead} outgoing · ↓{preview.Value.Behind} incoming · {(preview.Value.HasLocalChanges ? "local changes present" : "clean tree")} · {(preview.Value.IsFastForward ? "fast-forward available" : "merge/rebase may be needed")} · {preview.Value.Strategy}.";
        StatusMessage = "Review the pull preview and explicitly confirm before executing it.";
    }

    partial void OnPullStrategyChanged(string value)
    {
        PullPreview = null;
        ConfirmPull = false;
        PullPreviewSummary = "Preview Pull again after changing its strategy.";
    }

    [RelayCommand]
    private async Task PushAsync()
    {
        if (!EnsureRepository()) return;
        await RefreshBranchesAndRemotesAsync();
        var remote = Remotes.FirstOrDefault(item => item.IsPrimary) ?? Remotes.FirstOrDefault();
        var current = Branches.FirstOrDefault(branch => branch.IsCurrent && !branch.IsRemote);
        if (remote is null || current is null) { StatusMessage = "Select a local branch and configure a remote before pushing."; return; }
        if (ForceWithLease && !ConfirmForceWithLease) { StatusMessage = "Confirm force-with-lease before rewriting a remote branch."; return; }
        if (!TryBeginOperation(out var token, out var progress)) return;
        try
        {
            var result = await _workflows.PushAsync(_repository!, remote.Name, current.ShortName, false, ForceWithLease, token, progress);
            StatusMessage = result.IsSuccess ? $"Pushed {current.ShortName} to {remote.Name}{(ForceWithLease ? " with force-with-lease" : string.Empty)}." : result.Failure?.Message ?? "Push failed.";
            if (result.IsSuccess) await RefreshChangesAsync();
        }
        finally { ForceWithLease = false; ConfirmForceWithLease = false; EndOperation(); }
    }

    private async Task RefreshChangesAsync()
    {
        if (_repository is null) return;
        var result = await _status.GetStatusAsync(_repository, CancellationToken.None);
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? "Could not load repository status."; return; }
        _lastStatus = result.Value;
        Changes.Clear();
        AddChanges("Staged", result.Value.Staged); AddChanges("Unstaged", result.Value.Unstaged); AddChanges("Untracked", result.Value.Untracked); AddChanges("Conflicts", result.Value.Conflicts);
        RepositorySummary = $"{result.Value.CurrentBranch ?? "Detached HEAD"} · ↑{result.Value.Ahead} · ↓{result.Value.Behind} · {Changes.Count} changes";
        StatusMessage = result.Value.IsClean ? "Working tree is clean." : "Working tree updated.";
    }

    private void ShowDiff(DiffContent content, string path)
    {
        DisplayedDiff = new DiffDocument(content.Lines.Select(line => new DiffRow(line.OldLine, line.NewLine, line.Text, line.Kind switch { DiffLineKind.Added => DiffRowKind.Added, DiffLineKind.Deleted => DiffRowKind.Deleted, DiffLineKind.Header => DiffRowKind.Header, _ => DiffRowKind.Context })).ToArray());
        DiffVerticalOffset = 0;
        DiffMaximumOffset = Math.Max(0, (DisplayedDiff.Rows.Count * DisplayedDiff.RowHeight) - 280);
        DiffSummary = content.IsBinary ? "Binary file: Git does not provide text hunks." : $"{content.Lines.Count:N0} rows{(content.IsTruncated ? " (truncated safely)" : string.Empty)}";
        StatusMessage = $"Loaded diff for {path}.";
    }

    private async Task ActivateCreatedRepositoryAsync(OperationResult<Repository> result, string action)
    {
        if (!result.IsSuccess || result.Value is null) { StatusMessage = result.Failure?.Message ?? $"Could not {action.ToLowerInvariant()} the repository."; return; }
        _repository = result.Value;
        StatusMessage = $"{action} {_repository.DisplayName}.";
        await RefreshChangesAsync();
        await RefreshBranchesAndRemotesAsync();
        await SuggestIdentityAsync();
    }

    private async Task RefreshBranchesAndRemotesAsync()
    {
        if (_repository is null) return;
        var branches = await _workflows.GetBranchesAsync(_repository, CancellationToken.None);
        if (branches.IsSuccess && branches.Value is not null) Replace(Branches, branches.Value);
        else { StatusMessage = branches.Failure?.Message ?? "Could not load branches."; return; }
        var remotes = await _workflows.GetRemotesAsync(_repository, CancellationToken.None);
        if (remotes.IsSuccess && remotes.Value is not null) Replace(Remotes, remotes.Value);
    }

    private async Task RefreshMemoryAsync()
    {
        var snapshot = _memoryMonitor.Capture();
        var usage = await _store.GetCommitCacheUsageAsync(CancellationToken.None);
        var diffUsage = await _store.GetDiffCacheUsageAsync(CancellationToken.None);
        var comparisonUsage = await _store.GetBranchComparisonCacheUsageAsync(CancellationToken.None);
        MemoryUsage = DescribeMemory(snapshot, usage, diffUsage, comparisonUsage);
        IsMemoryAlertVisible = _memoryMonitor.IsSustainedOverThreshold(snapshot);
    }

    private async Task RefreshIdentitiesAsync()
    {
        Replace(GitIdentities, await _store.GetGitIdentitiesAsync(CancellationToken.None));
        Replace(SshIdentities, await _store.GetSshIdentitiesAsync(CancellationToken.None));
        Replace(IdentityRules, await _store.GetRepositoryIdentityRulesAsync(CancellationToken.None));
    }

    private async Task RefreshBranchPresetsAsync(bool includeDisabled = false)
    {
        var presets = await _branchPresets.GetAllAsync(CancellationToken.None);
        Replace(BranchPresets, includeDisabled ? presets : presets.Where(static preset => preset.IsEnabled));
    }

    private async Task SuggestIdentityAsync()
    {
        if (_repository is null) return;
        var identities = await _store.GetGitIdentitiesAsync(CancellationToken.None);
        var rules = await _store.GetRepositoryIdentityRulesAsync(CancellationToken.None);
        var selection = _identityRules.Evaluate(_repository, Remotes, identities, rules);
        if (selection.Selected is not null)
        {
            SelectedGitIdentity = selection.Selected;
            StatusMessage = $"Suggested local identity {selection.Selected.Name}; apply it explicitly from Settings when ready.";
        }
        else if (selection.Candidates.Count > 1)
        {
            StatusMessage = $"{selection.Candidates.Count} identity rules match this repository; choose an identity in Settings.";
        }
    }

    private bool EnsureRepository()
    {
        if (_repository is not null) return true;
        StatusMessage = "Open a repository first.";
        return false;
    }

    private void ClearActiveRepository()
    {
        _repository = null;
        _lastStatus = null;
        RepositoryPath = string.Empty;
        RepositorySummary = "No repository selected";
        Changes.Clear(); Commits.Clear(); Branches.Clear(); Remotes.Clear(); TemporarySaves.Clear(); RecoveryPoints.Clear(); ReflogEntries.Clear(); ConflictBlocks.Clear();
        DisplayedDiff = null;
    }

    [RelayCommand]
    private void CancelCurrentOperation()
    {
        _operationCancellation?.Cancel();
        OperationProgressText = "Cancellation requested…";
    }

    private bool TryBeginOperation(out CancellationToken cancellationToken, out IProgress<OperationProgress> progress)
    {
        if (_operationCancellation is not null) { StatusMessage = "Another Git operation is already running."; cancellationToken = CancellationToken.None; progress = new Progress<OperationProgress>(); return false; }
        _operationCancellation = new CancellationTokenSource();
        cancellationToken = _operationCancellation.Token;
        IsOperationRunning = true;
        OperationProgressText = "Git operation running…";
        progress = new Progress<OperationProgress>(update => OperationProgressText = update.Message);
        return true;
    }

    private void EndOperation()
    {
        _operationCancellation?.Dispose();
        _operationCancellation = null;
        IsOperationRunning = false;
        OperationProgressText = string.Empty;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _operationCancellation?.Cancel();
        _operationCancellation?.Dispose();
        _operationCancellation = null;
    }

    private bool TryGetSelectedChange(out string path, out bool staged)
    {
        path = string.Empty;
        staged = false;
        if (!EnsureRepository() || string.IsNullOrWhiteSpace(SelectedChange)) { StatusMessage = "Select a changed file first."; return false; }
        var separator = SelectedChange.LastIndexOf(" · ", StringComparison.Ordinal);
        if (separator < 0 || separator + 3 >= SelectedChange.Length) { StatusMessage = "The selected change has no valid path."; return false; }
        path = SelectedChange[(separator + 3)..];
        staged = SelectedChange.StartsWith("Staged:", StringComparison.Ordinal);
        return true;
    }

    private void SetView(string title)
    {
        ViewTitle = title;
        IsChangesView = title == "Changes"; IsHistoryView = title == "History"; IsBranchesView = title == "Branches"; IsCompareView = title == "Compare";
        IsTemporarySavesView = title == "Temporary saves"; IsRecoveryView = title == "Recovery"; IsSettingsView = title == "Settings"; IsConflictView = title == "Conflict resolution"; IsGitIgnoreView = title == "Git ignore"; IsRepositoriesView = title == "Repositories"; IsGitSetupView = title == "Git setup";
    }

    private void AddChanges(string group, IEnumerable<FileChange> changes)
    {
        foreach (var change in changes) Changes.Add($"{group}: {change.Kind} · {change.Path}");
    }

    private static void Replace<T>(ObservableCollection<T> destination, IEnumerable<T> source)
    {
        destination.Clear();
        foreach (var item in source) destination.Add(item);
    }

    private static string CombineConflictText(string first, string second) => first.EndsWith('\n') || string.IsNullOrEmpty(first) ? first + second : first + Environment.NewLine + second;

    partial void OnConflictResultChanged(string value) => RefreshConflictBlocks();

    private void RefreshConflictBlocks()
    {
        var selectedIndex = SelectedConflictBlock?.Index;
        var blocks = ConflictMarkerParser.Parse(ConflictResult);
        Replace(ConflictBlocks, blocks);
        SelectedConflictBlock = selectedIndex is not null ? FindConflictBlock(blocks, selectedIndex.Value) : blocks.Count > 0 ? blocks[0] : null;
    }

    private void ReplaceSelectedConflictBlock(Func<ConflictBlock, string> replacementFactory, string description)
    {
        var selected = SelectedConflictBlock;
        if (selected is null) { StatusMessage = "Select a complete conflict block first."; return; }
        var block = FindConflictBlock(ConflictMarkerParser.Parse(ConflictResult), selected.Index);
        if (block is null) { StatusMessage = "The selected conflict block changed; select it again before resolving."; RefreshConflictBlocks(); return; }
        ConflictResult = string.Concat(ConflictResult.AsSpan(0, block.StartOffset), replacementFactory(block), ConflictResult.AsSpan(block.StartOffset + block.Length));
        StatusMessage = $"Applied {description} to conflict block {block.Index}. Review the editable result before saving.";
    }

    private static ConflictBlock? FindConflictBlock(IReadOnlyList<ConflictBlock> blocks, int index)
    {
        for (var itemIndex = 0; itemIndex < blocks.Count; itemIndex++)
            if (blocks[itemIndex].Index == index) return blocks[itemIndex];
        return null;
    }
    private static (string Current, string Incoming) ConflictLabels(RepositoryOperationKind operation) => operation switch
    {
        RepositoryOperationKind.Rebase => ("Base branch content", "Commit being reapplied"),
        RepositoryOperationKind.Merge or RepositoryOperationKind.Pull => ("Current branch content", "Merged branch content"),
        RepositoryOperationKind.CherryPick => ("Current branch content", "Cherry-picked commit"),
        RepositoryOperationKind.Revert => ("Current branch content", "Reverted commit content"),
        _ => ("Current content", "Incoming content"),
    };
    private static string? NullIfWhiteSpace(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static long CommitCacheBudget(MemoryMode mode) => mode switch
    {
        MemoryMode.ReducedMemory => 4_000_000,
        MemoryMode.Performance => 80_000_000,
        _ => 24_000_000,
    };

    private static long DiffCacheBudget(MemoryMode mode) => mode switch
    {
        MemoryMode.ReducedMemory => 2_000_000,
        MemoryMode.Performance => 48_000_000,
        _ => 16_000_000,
    };

    private static long ComparisonCacheBudget(MemoryMode mode) => mode switch
    {
        MemoryMode.ReducedMemory => 1_000_000,
        MemoryMode.Performance => 32_000_000,
        _ => 16_000_000,
    };

    private static string DescribeMemory(MemorySnapshot snapshot, CommitCacheUsage usage, DiffCacheUsage diffUsage, BranchComparisonCacheUsage comparisonUsage) => $"Process working set {FormatBytes(snapshot.WorkingSetBytes)} · managed heap {FormatBytes(snapshot.ManagedBytes)} · history cache {FormatBytes(usage.Bytes)} across {usage.Pages} page(s) · diff cache {FormatBytes(diffUsage.Bytes)} across {diffUsage.Chunks} chunk(s) · comparison cache {FormatBytes(comparisonUsage.Bytes)} across {comparisonUsage.Entries} entry(s).";

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1_000 => $"{bytes} B",
        < 1_000_000 => $"{bytes / 1_000d:N1} KB",
        _ => $"{bytes / 1_000_000d:N1} MB",
    };
}
