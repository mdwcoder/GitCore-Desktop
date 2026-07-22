using Avalonia;
using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Git;
using CoreUtils.GitCore.Infrastructure;
using CoreUtils.GitCore.Providers;
using CoreUtils.GitCore.Storage;
using CoreUtils.GitCore.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CoreUtils.GitCore.App;

/// <summary>Application entry point.</summary>
internal static class Program
{
    [STAThread]
    private static async Task Main(string[] args)
    {
        Directory.CreateDirectory(AppPaths.DataDirectory);
        var services = new ServiceCollection();
        services.AddSingleton<IRepositoryStore>(_ => new SqliteRepositoryStore(AppPaths.DatabasePath));
        services.AddSingleton<GitProcessRunner>();
        services.AddSingleton<IGitInstallationService, GitInstallationService>();
        services.AddSingleton<IGitInstallationGuideService>(_ => new GitInstallationGuideService(Path.Combine(AppContext.BaseDirectory, "config", "git-install-manifest.json")));
        services.AddSingleton<IGitInstallationExecutor, GitInstallationExecutor>();
        services.AddSingleton<GitRepositoryService>();
        services.AddSingleton<IRepositoryDiscoveryService>(provider => provider.GetRequiredService<GitRepositoryService>());
        services.AddSingleton<IRepositoryManagementService, RepositoryManagementService>();
        services.AddSingleton<IRepositoryCreationService>(provider => provider.GetRequiredService<GitRepositoryService>());
        services.AddSingleton<IRepositoryStatusService>(provider => provider.GetRequiredService<GitRepositoryService>());
        services.AddSingleton<IHistoryService>(provider => provider.GetRequiredService<GitRepositoryService>());
        services.AddSingleton<ICommitService>(provider => provider.GetRequiredService<GitRepositoryService>());
        services.AddSingleton<GitDiffService>();
        services.AddSingleton<IDiffService>(provider => new CachedDiffService(provider.GetRequiredService<GitDiffService>(), provider.GetRequiredService<IRepositoryStore>()));
        services.AddSingleton<IConflictService, GitConflictService>();
        services.AddSingleton<IGitConfigurationService, GitConfigurationService>();
        services.AddSingleton<IGitWorkflowService, GitWorkflowService>();
        services.AddSingleton<IRepositoryOperationCoordinator, RepositoryOperationCoordinator>();
        services.AddSingleton<IProviderResolver, ProviderResolver>();
        services.AddSingleton<IIdentityRuleEvaluator, IdentityRuleEvaluator>();
        services.AddSingleton<IBranchNameFormatter, BranchNameFormatter>();
        services.AddSingleton<IBranchPresetService, BranchPresetService>();
        services.AddSingleton<IExternalNavigationService, ExternalNavigationService>();
        services.AddSingleton<IExternalToolService, ExternalToolService>();
        services.AddSingleton<IGitIgnoreTemplateService>(_ => new GitIgnoreTemplateService(Path.Combine(AppContext.BaseDirectory, "config", "gitignore-templates.json"), Path.Combine(AppPaths.DataDirectory, "cache", "gitignore")));
        services.AddSingleton<MemoryMonitor>();
        services.AddSingleton<IMemoryMonitor>(provider => provider.GetRequiredService<MemoryMonitor>());
        services.AddSingleton<SshKeyService>();
        services.AddSingleton<ISshKeyService>(provider => provider.GetRequiredService<SshKeyService>());
        services.AddTransient<MainWindowViewModel>();
        App.Services = services.BuildServiceProvider();
        await App.Services.GetRequiredService<IRepositoryStore>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Creates the Avalonia application builder.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
