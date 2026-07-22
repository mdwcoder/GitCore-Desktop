using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Verifies consent and allowlisting around user-selected Git installation options.</summary>
public sealed class GitInstallationExecutorTests
{
    [Fact]
    public async Task RequiresConsentBeforeOpeningOfficialManualDownload()
    {
        var navigation = new RecordingNavigation();
        var executor = new GitInstallationExecutor(navigation);
        var option = new GitInstallationOption("Official download", "manual", "https://git-scm.com/download/win", [], true);

        var rejected = await executor.ExecuteAsync(option, consentConfirmed: false, progress: null, TestContext.Current.CancellationToken);
        var opened = await executor.ExecuteAsync(option, consentConfirmed: true, progress: null, TestContext.Current.CancellationToken);

        Assert.False(rejected.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, rejected.Failure?.Category);
        Assert.True(opened.IsSuccess, opened.Failure?.Detail);
        Assert.Equal("https://git-scm.com/download/win", navigation.OpenedUri?.AbsoluteUri);
    }

    [Fact]
    public async Task RejectsManualDownloadHostOutsideOfficialGitSite()
    {
        var executor = new GitInstallationExecutor(new RecordingNavigation());
        var option = new GitInstallationOption("Unexpected", "manual", "https://example.invalid/git", [], true);

        var result = await executor.ExecuteAsync(option, consentConfirmed: true, progress: null, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, result.Failure?.Category);
    }

    private sealed class RecordingNavigation : IExternalNavigationService
    {
        public Uri? OpenedUri { get; private set; }

        public Task<OperationResult<string>> OpenUriAsync(Uri uri, CancellationToken cancellationToken)
        {
            OpenedUri = uri;
            return Task.FromResult(OperationResult<string>.Success(uri.AbsoluteUri));
        }
    }
}
