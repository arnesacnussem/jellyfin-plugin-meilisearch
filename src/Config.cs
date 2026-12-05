using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Meilisearch;

public class Config : BasePluginConfiguration
{
    public const int DefaultSearchTimeoutSeconds = 5;
    public const int MinSearchTimeoutSeconds = 1;
    public const int MaxSearchTimeoutSeconds = 60;
    public const int MaxMinimumRankingScore = 99;

    public Config()
    {
        ApiKey = string.Empty;
        Url = string.Empty;
        Debug = false;
        IndexName = string.Empty;
        MatchingStrategy = "last";
        SearchPeopleByNameOnly = false;
        SearchTimeoutSeconds = DefaultSearchTimeoutSeconds;
        MinimumRankingScore = 0;
    }

    public string ApiKey { get; set; }
    public string Url { get; set; }

    public bool Debug { get; set; }
    public string IndexName { get; set; }

    /// <summary>
    /// Meilisearch matchingStrategy: "last", "all", or "frequency".
    /// </summary>
    public string MatchingStrategy { get; set; }

    /// <summary>
    /// Whether a search for people alone matches only their names, not their biographies.
    /// </summary>
    public bool SearchPeopleByNameOnly { get; set; }

    /// <summary>
    /// Seconds a search may take before it counts as failed, so Jellyfin can answer from its own database instead.
    /// 1 to 60. Other values use the default of 5.
    /// </summary>
    public int SearchTimeoutSeconds { get; set; }

    /// <summary>
    /// <see cref="SearchTimeoutSeconds"/> if it is in range, otherwise <see cref="DefaultSearchTimeoutSeconds"/>.
    /// </summary>
    public int GetEffectiveSearchTimeoutSeconds() =>
        SearchTimeoutSeconds is >= MinSearchTimeoutSeconds and <= MaxSearchTimeoutSeconds
            ? SearchTimeoutSeconds
            : DefaultSearchTimeoutSeconds;

    /// <summary>
    /// Hits ranked below this score (0 to 99) are left out. 0 keeps all.
    /// </summary>
    public int MinimumRankingScore { get; set; }

    /// <summary>
    /// <see cref="MinimumRankingScore"/> capped at <see cref="MaxMinimumRankingScore"/>, as a Meilisearch
    /// rankingScoreThreshold. Null when it is 0 or less.
    /// </summary>
    public decimal? GetRankingScoreThreshold() =>
        MinimumRankingScore > 0
            ? Math.Min(MinimumRankingScore, MaxMinimumRankingScore) / 100m
            : null;

    /// <summary>
    /// Number of items read from the database by the last full reindex. Not shown on the config page.
    /// </summary>
    public int LastIndexedItemCount { get; set; }
}
