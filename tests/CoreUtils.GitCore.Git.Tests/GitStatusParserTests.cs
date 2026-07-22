using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git.Tests;

/// <summary>Tests porcelain v2 status parsing.</summary>
public sealed class GitStatusParserTests
{
    [Fact]
    public void ParsesBranchCountersAndFileGroups()
    {
        const string input = "# branch.oid abcdef\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +3 -2\0" +
            "1 M. N... 100644 100644 100644 abc def src/a.cs\0? notes.txt\0u UU N... 100644 100644 100644 100644 abc def ghi src/conflict.cs\0";

        var status = GitStatusParser.Parse(input, RepositoryOperationKind.Merge, true);

        Assert.Equal("main", status.CurrentBranch);
        Assert.Equal(3, status.Ahead);
        Assert.Equal(2, status.Behind);
        Assert.Single(status.Staged);
        Assert.Single(status.Untracked);
        Assert.Single(status.Conflicts);
        Assert.True(status.HasIndexLock);
    }
}
