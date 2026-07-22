using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests that installation guidance is manifest-driven and never executes a command.</summary>
public sealed class GitInstallationGuideServiceTests
{
    [Fact]
    public async Task ReturnsOnlyOptionsForCurrentPlatform()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-install-guide-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            var platform = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";
            var manifest = Path.Combine(directory, "manifest.json");
            await File.WriteAllTextAsync(manifest, $$"""{"schemaVersion":1,"options":[{"platform":"{{platform}}","source":"manual","label":"Current","command":"git-installer","arguments":["--review"],"requiresConsent":true},{"platform":"other","source":"manual","label":"Other","command":"other","arguments":[],"requiresConsent":true}]}""", cancellationToken);
            var service = new GitInstallationGuideService(manifest);

            var options = await service.GetOptionsAsync(cancellationToken);

            var option = Assert.Single(options);
            Assert.Equal("Current", option.Label);
            Assert.Equal("git-installer --review", option.DisplayCommand);
            Assert.True(option.RequiresConsent);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
