namespace Jellyfin.Plugin.Meilisearch.Tests;

public class ConfigTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(0, Config.DefaultSearchTimeoutSeconds)]
    [InlineData(-3, Config.DefaultSearchTimeoutSeconds)]
    [InlineData(61, Config.DefaultSearchTimeoutSeconds)]
    public void SearchTimeout_FallsBackToDefaultOutOfRange(int configured, int expected)
    {
        var config = new Config { SearchTimeoutSeconds = configured };

        Assert.Equal(expected, config.GetEffectiveSearchTimeoutSeconds());
    }

    [Fact]
    public void NewConfig_UsesDefaults()
    {
        var config = new Config();

        Assert.Equal(Config.DefaultSearchTimeoutSeconds, config.GetEffectiveSearchTimeoutSeconds());
        Assert.Null(config.GetRankingScoreThreshold());
        Assert.Equal("last", config.MatchingStrategy);
        Assert.Equal((5, 9), config.GetEffectiveMinWordSizesForTypos());
    }

    [Theory]
    [InlineData(4, 8, 4, 8)]
    [InlineData(1, 1, 1, 1)]
    [InlineData(255, 255, 255, 255)]
    [InlineData(0, 9, Config.DefaultMinWordSizeForOneTypo, 9)]
    [InlineData(256, 9, Config.DefaultMinWordSizeForOneTypo, 9)]
    [InlineData(4, 0, 4, Config.DefaultMinWordSizeForTwoTypos)]
    [InlineData(4, 300, 4, Config.DefaultMinWordSizeForTwoTypos)]
    // Meilisearch rejects two typos in shorter words than one.
    [InlineData(6, 3, 6, 6)]
    [InlineData(12, 0, 12, 12)]
    public void MinWordSizesForTypos_AreAlwaysAcceptedByMeilisearch(int oneTypo, int twoTypos, int expectedOne, int expectedTwo)
    {
        var config = new Config { MinWordSizeForOneTypo = oneTypo, MinWordSizeForTwoTypos = twoTypos };

        Assert.Equal((expectedOne, expectedTwo), config.GetEffectiveMinWordSizesForTypos());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-10, null)]
    [InlineData(1, 0.01)]
    [InlineData(50, 0.5)]
    [InlineData(99, 0.99)]
    [InlineData(150, 0.99)]
    public void RankingScoreThreshold_IsAFractionCappedBelowOne(int configured, double? expected)
    {
        var config = new Config { MinimumRankingScore = configured };

        Assert.Equal((decimal?)expected, config.GetRankingScoreThreshold());
    }
}
