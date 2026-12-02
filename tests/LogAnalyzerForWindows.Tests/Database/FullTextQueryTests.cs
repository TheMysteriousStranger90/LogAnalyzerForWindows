using LogAnalyzerForWindows.Database;

namespace LogAnalyzerForWindows.Tests.Database;

public sealed class FullTextQueryTests
{
    [Theory]
    [InlineData("disk", "\"disk\"*")]
    [InlineData("  disk   error ", "\"disk\"* AND \"error\"*")]
    [InlineData("say\"hi", "\"say\"\"hi\"*")]
    [InlineData("ошибка", "\"ошибка\"*")]
    public void Build_Words_BecomeQuotedPrefixTermsJoinedWithAnd(string text, string expected)
    {
        // Act and Assert
        Assert.Equal(expected, FullTextQuery.Build(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("% - ^ *")]
    public void Build_NothingToSearch_ReturnsNull(string? text)
    {
        // Act and Assert
        Assert.Null(FullTextQuery.Build(text));
    }
}
