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
