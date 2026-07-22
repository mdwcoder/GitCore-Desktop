using CoreUtils.GitCore.Infrastructure;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests deterministic Git-safe names from the branch preset UI.</summary>
public sealed class BranchNameFormatterTests
{
    [Fact]
    public void FormatsPresetTicketAndDescription()
    {
        var name = new BranchNameFormatter().Format("feature", "CORE-123", "Add fast diff renderer");

        Assert.Equal("feature/core-123/add-fast-diff-renderer", name);
    }

    [Fact]
    public void RejectsUnsafeOrEmptyInputs()
    {
        var formatter = new BranchNameFormatter();

        Assert.Null(formatter.Format("feature", null, ""));
        Assert.Null(formatter.Format("feature", "..", "valid"));
        Assert.Null(formatter.Format("feature", null, "valid", "_"));
    }
}
