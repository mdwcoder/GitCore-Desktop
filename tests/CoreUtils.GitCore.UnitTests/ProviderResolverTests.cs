using CoreUtils.GitCore.Providers;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Provider URL normalization tests.</summary>
public sealed class ProviderResolverTests
{
    [Fact]
    public void ParsesScpLikeGitHubUrl()
    {
        var resolver = new ProviderResolver();

        var parsed = resolver.TryParse("git@github.com:coreutils/gitcore-desktop.git", out var address);

        Assert.True(parsed);
        Assert.NotNull(address);
        Assert.Equal("github.com", address.Host);
        Assert.Equal("coreutils", address.Owner);
        Assert.Equal("gitcore-desktop", address.Repository);
    }

    [Fact]
    public void BuildsGitHubComparisonLink()
    {
        var resolver = new ProviderResolver();
        Assert.True(resolver.TryParse("https://github.com/coreutils/gitcore-desktop.git", out var address));

        var link = resolver.BuildPullRequestLink(address!, "main", "feature/fast-diff");

        Assert.NotNull(link?.CreateUri);
        Assert.Contains("compare/main...feature%2Ffast-diff", link.CreateUri!.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public void ConvertsSelfHostedPathBetweenHttpsAndSsh()
    {
        var resolver = new ProviderResolver();
        Assert.True(resolver.TryParse("https://git.example.invalid:8443/platform/tools/gitcore.git", out var address));

        Assert.Equal("ssh://git@git.example.invalid:8443/platform/tools/gitcore.git", resolver.ToSshUrl(address!));
        Assert.Equal("https://git.example.invalid:8443/platform/tools/gitcore.git", resolver.ToHttpsUrl(address!));
    }

    [Fact]
    public void BuildsProviderSshSettingsLinkWithoutProviderApi()
    {
        var resolver = new ProviderResolver();
        Assert.True(resolver.TryParse("ssh://git@gitlab.example.invalid:8443/platform/tools/gitcore.git", out var address));

        var uri = resolver.BuildSshSetupUri(address!);

        Assert.Equal("https://gitlab.example.invalid:8443/platform/-/profile/keys", uri?.AbsoluteUri);
    }
}
