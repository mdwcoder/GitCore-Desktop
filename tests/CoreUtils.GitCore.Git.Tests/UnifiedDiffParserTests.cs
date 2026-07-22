using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.Git.Tests;

/// <summary>Tests unified-diff line mapping.</summary>
public sealed class UnifiedDiffParserTests
{
    [Fact]
    public void MapsHunksAndOldNewLineNumbers()
    {
        const string diff = "diff --git a/a.txt b/a.txt\n--- a/a.txt\n+++ b/a.txt\n@@ -2,2 +2,3 @@\n same\n-old\n+new\n+extra\n";

        var parsed = UnifiedDiffParser.Parse("a.txt", diff, false);

        Assert.Contains(parsed.Lines, line => line.Kind == DiffLineKind.Context && line.OldLine == 2 && line.NewLine == 2 && line.Text == "same");
        Assert.Contains(parsed.Lines, line => line.Kind == DiffLineKind.Deleted && line.OldLine == 3 && line.NewLine is null && line.Text == "old");
        Assert.Contains(parsed.Lines, line => line.Kind == DiffLineKind.Added && line.OldLine is null && line.NewLine == 3 && line.Text == "new");
    }
}
