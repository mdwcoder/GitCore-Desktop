using CoreUtils.GitCore.Application;
using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Infrastructure;

/// <summary>Matches local repository context to Git identities using explicit, non-secret rules.</summary>
public sealed class IdentityRuleEvaluator : IIdentityRuleEvaluator
{
    private readonly IProviderResolver _providers;

    /// <summary>Creates the evaluator using provider-neutral remote parsing.</summary>
    public IdentityRuleEvaluator(IProviderResolver providers) => _providers = providers;

    /// <inheritdoc />
    public IdentitySelection Evaluate(Repository repository, IReadOnlyList<Remote> remotes, IReadOnlyList<GitIdentity> identities, IReadOnlyList<RepositoryIdentityRule> rules)
    {
        var addresses = remotes.Select(remote => _providers.TryParse(remote.FetchUrl, out var address) ? address : null).Where(static address => address is not null).Cast<RemoteAddress>().ToArray();
        var ranked = new Dictionary<Guid, int>();
        foreach (var rule in rules)
        {
            if (!identities.Any(identity => identity.Id == rule.GitIdentityId) || !Matches(rule, repository, addresses, out var matchedCriteria)) continue;
            var score = (rule.Priority * 100) + matchedCriteria;
            if (!ranked.TryGetValue(rule.GitIdentityId, out var current) || score > current) ranked[rule.GitIdentityId] = score;
        }
        if (ranked.Count == 0) return new IdentitySelection(null, []);
        var highest = ranked.Values.Max();
        var candidates = identities.Where(identity => ranked.TryGetValue(identity.Id, out var score) && score == highest).OrderBy(identity => identity.Name, StringComparer.Ordinal).ToArray();
        return new IdentitySelection(candidates.Length == 1 ? candidates[0] : null, candidates);
    }

    private static bool Matches(RepositoryIdentityRule rule, Repository repository, IReadOnlyList<RemoteAddress> addresses, out int matchedCriteria)
    {
        matchedCriteria = 0;
        if (string.IsNullOrWhiteSpace(rule.Host) && string.IsNullOrWhiteSpace(rule.Owner) && string.IsNullOrWhiteSpace(rule.RepositoryName) && string.IsNullOrWhiteSpace(rule.LocalPathPrefix)) return false;
        if (!string.IsNullOrWhiteSpace(rule.LocalPathPrefix))
        {
            if (!repository.Path.StartsWith(Path.GetFullPath(rule.LocalPathPrefix), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return false;
            matchedCriteria++;
        }
        foreach (var address in addresses)
        {
            if (!string.IsNullOrWhiteSpace(rule.Host) && !string.Equals(rule.Host, address.Host, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(rule.Owner) && !string.Equals(rule.Owner, address.Owner, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(rule.RepositoryName) && !string.Equals(rule.RepositoryName, address.Repository, StringComparison.OrdinalIgnoreCase)) continue;
            matchedCriteria += (!string.IsNullOrWhiteSpace(rule.Host) ? 1 : 0) + (!string.IsNullOrWhiteSpace(rule.Owner) ? 1 : 0) + (!string.IsNullOrWhiteSpace(rule.RepositoryName) ? 1 : 0);
            return true;
        }
        return string.IsNullOrWhiteSpace(rule.Host) && string.IsNullOrWhiteSpace(rule.Owner) && string.IsNullOrWhiteSpace(rule.RepositoryName) && matchedCriteria > 0;
    }
}
