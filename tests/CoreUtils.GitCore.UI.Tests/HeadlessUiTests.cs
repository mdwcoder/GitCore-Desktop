using Avalonia;
using Avalonia.Headless;
using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Git;
using CoreUtils.GitCore.Infrastructure;
using CoreUtils.GitCore.Providers;
using CoreUtils.GitCore.Storage;
using CoreUtils.GitCore.UI.Controls;
using CoreUtils.GitCore.UI.ViewModels;
using CoreUtils.GitCore.UI.Views;
using Xunit;

namespace CoreUtils.GitCore.UI.Tests;

/// <summary>Creates the primary Avalonia view and virtual diff control without a display server.</summary>
public sealed class HeadlessUiTests
{
    private static readonly object InitializationLock = new();
    private static bool _initialized;

    [Fact]
    public void MainWindowAndVirtualDiffControlCanBeCreatedHeadlessly()
    {
        EnsureAvalonia();
        var window = new MainWindow();
        var document = new DiffDocument([
            new DiffRow(1, 1, "context", DiffRowKind.Context),
            new DiffRow(null, 2, "added", DiffRowKind.Added),
            new DiffRow(3, null, "removed", DiffRowKind.Deleted),
        ]);
        var control = new DiffViewerControl { Document = document };

        control.Measure(new Size(640, 280));
        control.Arrange(new Rect(0, 0, 640, 280));

        Assert.NotNull(window.Content);
        Assert.Same(document, control.Document);
        Assert.True(control.DesiredSize.Width >= 0);
    }

    [Fact]
    public async Task ViewModelNavigationLoadsLocalSettingsWithoutAnActiveRepository()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ui-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var store = new SqliteRepositoryStore(Path.Combine(directory, "cache.db"));
            await store.InitializeAsync(CancellationToken.None);
            using var viewModel = CreateViewModel(store, directory);

            viewModel.ShowCompareCommand.Execute(null);
            Assert.True(viewModel.IsCompareView);
            Assert.Equal("Compare", viewModel.ViewTitle);

            await viewModel.ShowSettingsCommand.ExecuteAsync(null);
            Assert.True(viewModel.IsSettingsView);
            Assert.Equal("Settings", viewModel.ViewTitle);
            Assert.Equal(10, viewModel.BranchPresets.Count);

            await viewModel.ShowBranchesCommand.ExecuteAsync(null);
            Assert.True(viewModel.IsBranchesView);
            Assert.Equal("Branches", viewModel.ViewTitle);
            Assert.Equal(10, viewModel.BranchPresets.Count);

            await viewModel.OptimizeMemoryCommand.ExecuteAsync(null);
            Assert.Equal(MemoryMode.ReducedMemory, viewModel.MemoryMode);
            Assert.Contains("comparison", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static void EnsureAvalonia()
    {
        lock (InitializationLock)
        {
            if (_initialized) return;
            AppBuilder.Configure<TestApplication>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions())
                .SetupWithoutStarting();
            _initialized = true;
        }
    }

    private static MainWindowViewModel CreateViewModel(SqliteRepositoryStore store, string directory)
    {
        var runner = new GitProcessRunner();
        var repositories = new GitRepositoryService(runner, store);
        var navigation = new ExternalNavigationService();
        var providers = new ProviderResolver();
        return new MainWindowViewModel(
            repositories,
            new RepositoryManagementService(store),
            repositories,
            new GitInstallationService(runner),
            new GitInstallationGuideService(Path.Combine(directory, "git-install-manifest.json")),
            new GitInstallationExecutor(navigation),
            repositories,
            repositories,
            repositories,
            new CachedDiffService(new GitDiffService(runner), store),
            new GitConflictService(runner),
            new GitWorkflowService(runner, store),
            store,
            new MemoryMonitor(),
            new GitConfigurationService(runner),
            new SshKeyService(Path.Combine(directory, "ssh")),
            providers,
            new IdentityRuleEvaluator(providers),
            new BranchNameFormatter(),
            new BranchPresetService(store),
            navigation,
            new ExternalToolService(),
            new GitIgnoreTemplateService(Path.Combine(directory, "gitignore-templates.json"), Path.Combine(directory, "gitignore-cache")));
    }

    private sealed class TestApplication : Avalonia.Application;
}
