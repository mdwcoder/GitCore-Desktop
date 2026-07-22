using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Ensures platform launchers are never invoked for an invalid repository path.</summary>
public sealed class ExternalToolServiceTests
{
    [Fact]
    public void ReportsOnlyKnownEditorsAndAlwaysIncludesTheSystemDefault()
    {
        var editors = new ExternalToolService().GetAvailableEditors();

        Assert.Contains(editors, editor => editor.Id == "system" && editor.IsAvailable);
        Assert.All(editors, editor => Assert.True(editor.Id is "system" or "cursor" or "vscode" or "visualstudio" or "zed"));
    }

    [Fact]
    public async Task RejectsMissingDirectoryBeforeLaunchingExternalTool()
    {
        var missing = Path.Combine(Path.GetTempPath(), "gitcore-missing-" + Guid.NewGuid().ToString("N"));
        var service = new ExternalToolService();

        var folder = await service.OpenFolderAsync(missing, TestContext.Current.CancellationToken);
        var terminal = await service.OpenTerminalAsync(missing, TestContext.Current.CancellationToken);

        Assert.False(folder.IsSuccess);
        Assert.False(terminal.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, folder.Failure?.Category);
        Assert.Equal(GitFailureCategory.Validation, terminal.Failure?.Category);
    }

    [Fact]
    public async Task RejectsMissingFileBeforeLaunchingExternalTool()
    {
        var missing = Path.Combine(Path.GetTempPath(), "gitcore-missing-" + Guid.NewGuid().ToString("N"), "conflict.txt");
        var result = await new ExternalToolService().OpenFileAsync(missing, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(GitFailureCategory.Validation, result.Failure?.Category);
    }
}
