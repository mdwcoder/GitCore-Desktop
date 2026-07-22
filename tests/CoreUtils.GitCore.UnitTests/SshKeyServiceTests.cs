using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests isolated OpenSSH configuration generation without creating user keys.</summary>
public sealed class SshKeyServiceTests
{
    [Fact]
    public async Task WritesOnlyApplicationOwnedIdentityPaths()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ssh-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            var privatePath = Path.Combine(directory, "identities", "one", "id_ed25519");
            Directory.CreateDirectory(Path.GetDirectoryName(privatePath)!);
            await File.WriteAllTextAsync(privatePath, "not a real key", cancellationToken);
            var service = new SshKeyService(directory);
            var identity = new SshIdentity(Guid.NewGuid(), Guid.NewGuid(), "github.com", 22, "git", "gitcore-test", privatePath, "ssh-ed25519 AAAA", "SHA256:test");

            var written = await service.WriteConfigurationAsync([identity], cancellationToken);

            Assert.True(written.IsSuccess, written.Failure?.Detail);
            var config = await File.ReadAllTextAsync(written.Value!, cancellationToken);
            Assert.Contains("Host gitcore-test", config, StringComparison.Ordinal);
            Assert.Contains("IdentitiesOnly yes", config, StringComparison.Ordinal);
            Assert.DoesNotContain("Include", config, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RejectsPrivateKeyOutsideApplicationStorage()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ssh-" + Guid.NewGuid().ToString("N"));
        var outside = Path.Combine(Path.GetTempPath(), "gitcore-ssh-outside-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            await File.WriteAllTextAsync(outside, "not a real key", cancellationToken);
            var service = new SshKeyService(directory);
            var identity = new SshIdentity(Guid.NewGuid(), Guid.NewGuid(), "github.com", 22, "git", "gitcore-test", outside, "ssh-ed25519 AAAA", "SHA256:test");

            var written = await service.WriteConfigurationAsync([identity], cancellationToken);

            Assert.False(written.IsSuccess);
            Assert.Equal(GitFailureCategory.Validation, written.Failure?.Category);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            if (File.Exists(outside)) File.Delete(outside);
        }
    }

    [Fact]
    public async Task DeletesOnlyOwnedIdentityDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gitcore-ssh-" + Guid.NewGuid().ToString("N"));
        var cancellationToken = TestContext.Current.CancellationToken;
        try
        {
            var privatePath = Path.Combine(directory, "identities", "one", "id_ed25519");
            Directory.CreateDirectory(Path.GetDirectoryName(privatePath)!);
            await File.WriteAllTextAsync(privatePath, "not a real key", cancellationToken);
            var service = new SshKeyService(directory);
            var identity = new SshIdentity(Guid.NewGuid(), Guid.NewGuid(), "github.com", 22, "git", "gitcore-test", privatePath, "ssh-ed25519 AAAA", "SHA256:test");

            var deleted = await service.DeleteIdentityAsync(identity, cancellationToken);

            Assert.True(deleted.IsSuccess, deleted.Failure?.Detail);
            Assert.False(Directory.Exists(Path.GetDirectoryName(privatePath)!));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
