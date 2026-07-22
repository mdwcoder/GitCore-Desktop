using CoreUtils.GitCore.Infrastructure;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Offline ignore-template merge tests.</summary>
public sealed class GitIgnoreTemplateServiceTests
{
    [Fact]
    public async Task RefreshesChecksumVerifiedTemplateAndUsesItOffline()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ignore-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            var payload = "# runtime\nout/\n";
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
            var manifest = Path.Combine(directory, "templates.json");
            var manifestJson = $"{{\"schemaVersion\":1,\"templates\":[{{\"name\":\"Runtime\",\"version\":\"1\",\"url\":\"https://example.invalid/runtime.gitignore\",\"sha256\":\"{checksum}\",\"lines\":[\"# bundled\",\"bin/\"]}}]}}";
            await File.WriteAllTextAsync(manifest, manifestJson + "\n", cancellationToken);
            using var client = new HttpClient(new StaticResponseHandler(payload));
            var service = new GitIgnoreTemplateService(manifest, Path.Combine(directory, "cache"), client);

            var refreshed = await service.RefreshAsync(cancellationToken);

            Assert.True(refreshed.IsSuccess, refreshed.Failure?.Detail);
            Assert.Equal(1, refreshed.Value);
            var template = Assert.Single(await service.GetTemplatesAsync(cancellationToken));
            Assert.Equal(["# runtime", "out/"], template.Lines);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CombinesTemplatesWithoutRemovingCommentsOrDuplicatingLines()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ignore-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            Directory.CreateDirectory(directory);
            var manifest = Path.Combine(directory, "templates.json");
            await File.WriteAllTextAsync(manifest, "{\"schemaVersion\":1,\"templates\":[{\"name\":\"DotNet\",\"version\":\"builtin\",\"url\":null,\"sha256\":null,\"lines\":[\"# .NET\",\"bin/\",\"obj/\"]}]}\n", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(directory, ".gitignore"), "# existing\nbin/\n", cancellationToken);
            var service = new GitIgnoreTemplateService(manifest);

            var applied = await service.ApplyAsync(directory, ["DotNet"], ["local.settings.json", "bin/"], cancellationToken);

            Assert.True(applied.IsSuccess, applied.Failure?.Detail);
            var lines = await File.ReadAllLinesAsync(Path.Combine(directory, ".gitignore"), cancellationToken);
            Assert.Equal(["# existing", "bin/", "# .NET", "obj/", "local.settings.json"], lines);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class StaticResponseHandler(string payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload, Encoding.UTF8) });
    }
}
