using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Providers;

/// <summary>Resolves conventional Git hosting URLs without requiring provider APIs.</summary>
public sealed class ProviderResolver : IProviderResolver
{
    /// <inheritdoc />
    public bool TryParse(string remoteUrl, out RemoteAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(remoteUrl))
        {
            return false;
        }

        var source = remoteUrl.Trim();
        if (TryParseScpLike(source, out address))
        {
            return true;
        }

        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        var repository = RemoveGitSuffix(segments[^1]);
        var owner = segments[^2];
        var prefix = segments.Length > 2 ? string.Join('/', segments[..^2]) : null;
        address = new RemoteAddress(uri.Scheme, uri.Host, uri.IsDefaultPort ? null : uri.Port, owner, repository, prefix, source);
        return true;
    }

    /// <inheritdoc />
    public PullRequestLink? BuildPullRequestLink(RemoteAddress address, string baseBranch, string headBranch)
    {
        if (string.IsNullOrWhiteSpace(baseBranch) || string.IsNullOrWhiteSpace(headBranch))
        {
            return null;
        }

        var webBase = WebBase(address);
        var repositoryPath = string.IsNullOrEmpty(address.PathPrefix)
            ? $"{address.Owner}/{address.Repository}"
            : $"{address.PathPrefix}/{address.Owner}/{address.Repository}";
        var webUri = new Uri($"{webBase}/{repositoryPath}");
        var escapedBase = Uri.EscapeDataString(baseBranch);
        var escapedHead = Uri.EscapeDataString(headBranch);

        if (address.Host.Contains("github", StringComparison.OrdinalIgnoreCase))
        {
            return new PullRequestLink(webUri, new Uri($"{webUri}/compare/{escapedBase}...{escapedHead}?expand=1"), "GitHub");
        }

        if (address.Host.Contains("gitlab", StringComparison.OrdinalIgnoreCase))
        {
            return new PullRequestLink(webUri, new Uri($"{webUri}/-/merge_requests/new?merge_request%5Bsource_branch%5D={escapedHead}&merge_request%5Btarget_branch%5D={escapedBase}"), "GitLab");
        }

        if (address.Host.Contains("bitbucket", StringComparison.OrdinalIgnoreCase))
        {
            return new PullRequestLink(webUri, new Uri($"{webUri}/pull-requests/new?source={escapedHead}&dest={escapedBase}"), "Bitbucket");
        }

        if (address.Host.Contains("gitea", StringComparison.OrdinalIgnoreCase) || address.Host.Contains("forgejo", StringComparison.OrdinalIgnoreCase))
        {
            return new PullRequestLink(webUri, new Uri($"{webUri}/compare/{escapedBase}...{escapedHead}"), "Gitea-compatible");
        }

        return new PullRequestLink(webUri, null, "Generic");
    }

    /// <inheritdoc />
    public Uri? BuildSshSetupUri(RemoteAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (Uri.CheckHostName(address.Host) == UriHostNameType.Unknown) return null;
        var webBase = WebBase(address);
        var providerRoot = string.IsNullOrEmpty(address.PathPrefix) ? webBase : $"{webBase}/{address.PathPrefix}";
        if (address.Host.Contains("github", StringComparison.OrdinalIgnoreCase)) return new Uri($"{providerRoot}/settings/keys");
        if (address.Host.Contains("gitlab", StringComparison.OrdinalIgnoreCase)) return new Uri($"{providerRoot}/-/profile/keys");
        if (address.Host.Equals("bitbucket.org", StringComparison.OrdinalIgnoreCase)) return new Uri("https://bitbucket.org/account/settings/ssh-keys/");
        if (address.Host.Contains("bitbucket", StringComparison.OrdinalIgnoreCase)) return new Uri($"{providerRoot}/plugins/servlet/ssh-keys");
        if (address.Host.Contains("gitea", StringComparison.OrdinalIgnoreCase) || address.Host.Contains("forgejo", StringComparison.OrdinalIgnoreCase)) return new Uri($"{providerRoot}/user/settings/keys");
        return null;
    }

    /// <inheritdoc />
    public string ToSshUrl(RemoteAddress address, string sshUser = "git")
    {
        ArgumentNullException.ThrowIfNull(address);
        if (string.IsNullOrWhiteSpace(sshUser) || sshUser.Any(char.IsWhiteSpace)) throw new ArgumentException("The SSH user is invalid.", nameof(sshUser));
        var path = RepositoryPath(address);
        return address.Port is null or 22
            ? $"{sshUser}@{address.Host}:{path}.git"
            : $"ssh://{Uri.EscapeDataString(sshUser)}@{address.Host}:{address.Port}/{path}.git";
    }

    /// <inheritdoc />
    public string ToHttpsUrl(RemoteAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var authority = address.Port is null or 443 ? address.Host : $"{address.Host}:{address.Port}";
        return $"https://{authority}/{RepositoryPath(address)}.git";
    }

    private static bool TryParseScpLike(string source, out RemoteAddress? address)
    {
        address = null;
        var at = source.IndexOf('@');
        var colon = source.IndexOf(':');
        if (at <= 0 || colon <= at + 1 || source.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        var host = source[(at + 1)..colon];
        var parts = source[(colon + 1)..].Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        address = new RemoteAddress("ssh", host, null, parts[^2], RemoveGitSuffix(parts[^1]), parts.Length > 2 ? string.Join('/', parts[..^2]) : null, source);
        return true;
    }

    private static string RemoveGitSuffix(string name) => name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static string WebBase(RemoteAddress address)
    {
        var authority = address.Port is null or 443 ? address.Host : $"{address.Host}:{address.Port}";
        return $"https://{authority}";
    }

    private static string RepositoryPath(RemoteAddress address) => string.IsNullOrEmpty(address.PathPrefix)
        ? $"{address.Owner}/{address.Repository}"
        : $"{address.PathPrefix}/{address.Owner}/{address.Repository}";
}
