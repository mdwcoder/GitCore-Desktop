using System.Net;
using System.Security.Cryptography;
using System.Text;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests streaming checksum validation for direct installer downloads without external network access.</summary>
public sealed class VerifiedInstallerDownloaderTests
{
    [Fact]
    public async Task SavesOnlyChecksumVerifiedPayload()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-installer-" + Guid.NewGuid().ToString("N"));
        var payload = "verified installer bytes";
        try
        {
            using var client = new HttpClient(new ResponseHandler(payload));
            var downloader = new VerifiedInstallerDownloader(client, directory);
            var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

            var result = await downloader.DownloadAsync(new Uri("https://example.invalid/git-installer.exe"), checksum, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, result.Failure?.Detail);
            Assert.Equal(payload, await File.ReadAllTextAsync(result.Value!, TestContext.Current.CancellationToken));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DeletesPayloadWhenChecksumDoesNotMatch()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-installer-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var client = new HttpClient(new ResponseHandler("unexpected bytes"));
            var downloader = new VerifiedInstallerDownloader(client, directory);

            var result = await downloader.DownloadAsync(new Uri("https://example.invalid/git-installer.exe"), new string('0', 64), TestContext.Current.CancellationToken);

            Assert.False(result.IsSuccess);
            Assert.Empty(Directory.Exists(directory) ? Directory.GetFiles(directory) : []);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class ResponseHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8) });
    }
}
