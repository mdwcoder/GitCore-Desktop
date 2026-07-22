using CoreUtils.GitCore.Domain;
using CoreUtils.GitCore.Infrastructure;
using CoreUtils.GitCore.Providers;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests conservative, non-mutating selection of a single Git identity.</summary>
public sealed class IdentityRuleEvaluatorTests
{
    [Fact]
    public void SelectsOnlyTheHighestUnambiguousMatchingIdentity()
    {
        var work = new GitIdentity(Guid.NewGuid(), "Work", "Work User", "work@example.invalid", "github.com");
        var personal = new GitIdentity(Guid.NewGuid(), "Personal", "Personal User", "personal@example.invalid", "github.com");
        var repository = new Repository(RepositoryId.New(), "/projects/core", "/projects/core/.git", "/projects/core/.git", "core", true, DateTimeOffset.UtcNow);
        var remotes = new[] { new Remote("origin", "git@github.com:coreutils/gitcore-desktop.git", "git@github.com:coreutils/gitcore-desktop.git", true) };
        var rules = new[]
        {
            new RepositoryIdentityRule(Guid.NewGuid(), personal.Id, "github.com", null, null, null, 0),
            new RepositoryIdentityRule(Guid.NewGuid(), work.Id, "github.com", "coreutils", "gitcore-desktop", null, 0),
        };

        var selection = new IdentityRuleEvaluator(new ProviderResolver()).Evaluate(repository, remotes, [work, personal], rules);

        Assert.Equal(work, selection.Selected);
        Assert.Single(selection.Candidates);
    }

    [Fact]
    public void LeavesAmbiguousRulesForUserSelection()
    {
        var first = new GitIdentity(Guid.NewGuid(), "First", "First", "first@example.invalid", null);
        var second = new GitIdentity(Guid.NewGuid(), "Second", "Second", "second@example.invalid", null);
        var repository = new Repository(RepositoryId.New(), "/projects/core", "/projects/core/.git", "/projects/core/.git", "core", true, DateTimeOffset.UtcNow);
        var remotes = new[] { new Remote("origin", "https://git.example.invalid/team/core.git", "https://git.example.invalid/team/core.git", true) };
        var rules = new[]
        {
            new RepositoryIdentityRule(Guid.NewGuid(), first.Id, "git.example.invalid", null, null, null, 1),
            new RepositoryIdentityRule(Guid.NewGuid(), second.Id, "git.example.invalid", null, null, null, 1),
        };

        var selection = new IdentityRuleEvaluator(new ProviderResolver()).Evaluate(repository, remotes, [first, second], rules);

        Assert.Null(selection.Selected);
        Assert.Equal(2, selection.Candidates.Count);
    }
}
