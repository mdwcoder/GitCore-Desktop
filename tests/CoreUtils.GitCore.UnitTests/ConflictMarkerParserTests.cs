using CoreUtils.GitCore.Domain;

namespace CoreUtils.GitCore.UnitTests;

/// <summary>Tests marker parsing used by selected-block conflict actions.</summary>
public sealed class ConflictMarkerParserTests
{
    [Fact]
    public void ParsesMultipleCompleteMarkerBlocksWithoutChangingTheirText()
    {
        const string result = "before\n<<<<<<< HEAD\ncurrent one\n=======\nincoming one\n>>>>>>> feature\nbetween\n<<<<<<< HEAD\ncurrent two\n=======\nincoming two\n>>>>>>> feature\nafter\n";

        var blocks = ConflictMarkerParser.Parse(result);

        Assert.Collection(blocks,
            first =>
            {
                Assert.Equal(1, first.Index);
                Assert.Equal("current one\n", first.Current);
                Assert.Equal("incoming one\n", first.Incoming);
            },
            second =>
            {
                Assert.Equal(2, second.Index);
                Assert.Equal("current two\n", second.Current);
                Assert.Equal("incoming two\n", second.Incoming);
            });
        Assert.Equal("before\ncurrent one\nbetween\n<<<<<<< HEAD\ncurrent two\n=======\nincoming two\n>>>>>>> feature\nafter\n", string.Concat(result.AsSpan(0, blocks[0].StartOffset), blocks[0].Current, result.AsSpan(blocks[0].StartOffset + blocks[0].Length)));
    }

    [Fact]
    public void IgnoresDiff3BaseSectionAndIncompleteMarkers()
    {
        const string diff3 = "<<<<<<< HEAD\ncurrent\n||||||| base\nbase\n=======\nincoming\n>>>>>>> feature\n";

        var block = Assert.Single(ConflictMarkerParser.Parse(diff3));

        Assert.Equal("current\n||||||| base\nbase\n", block.Current);
        Assert.Equal("incoming\n", block.Incoming);
        Assert.Empty(ConflictMarkerParser.Parse("<<<<<<< HEAD\nincomplete\n"));
    }
}
