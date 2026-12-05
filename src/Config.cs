using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Meilisearch;

public class Config : BasePluginConfiguration
{
    public const int DefaultSearchTimeoutSeconds = 5;
    public const int MinSearchTimeoutSeconds = 1;
    public const int MaxSearchTimeoutSeconds = 60;
    public const int MaxMinimumRankingScore = 99;

    // Meilisearch's own defaults for typoTolerance.minWordSizeForTypos, and the largest value it accepts.
    public const int DefaultMinWordSizeForOneTypo = 5;
    public const int DefaultMinWordSizeForTwoTypos = 9;
    public const int MaxMinWordSizeForTypos = 255;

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
        MinWordSizeForOneTypo = DefaultMinWordSizeForOneTypo;
        MinWordSizeForTwoTypos = DefaultMinWordSizeForTwoTypos;
        ItemLinkBaseUrl = string.Empty;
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
    /// Shortest word, in letters, in which a search term may have one typo and still match. Meilisearch's default is 5,
    /// so a typo in a shorter word such as "hary" finds nothing.
    /// </summary>
    public int MinWordSizeForOneTypo { get; set; }

    /// <summary>
    /// Shortest word, in letters, in which a search term may have two typos. Meilisearch's default is 9.
    /// </summary>
    public int MinWordSizeForTwoTypos { get; set; }

    /// <summary>
    /// <see cref="MinWordSizeForOneTypo"/> and <see cref="MinWordSizeForTwoTypos"/> as Meilisearch accepts them: each
    /// from 1 to 255, otherwise its default, and two typos never allowed in shorter words than one.
    /// </summary>
    public (int OneTypo, int TwoTypos) GetEffectiveMinWordSizesForTypos()
    {
        var oneTypo = MinWordSizeForOneTypo is >= 1 and <= MaxMinWordSizeForTypos
            ? MinWordSizeForOneTypo
            : DefaultMinWordSizeForOneTypo;
        var twoTypos = MinWordSizeForTwoTypos is >= 1 and <= MaxMinWordSizeForTypos
            ? MinWordSizeForTwoTypos
            : DefaultMinWordSizeForTwoTypos;
        return (oneTypo, Math.Max(oneTypo, twoTypos));
    }

    /// <summary>
    /// The address Jellyfin is reached at, such as https://jellyfin.example.com, from which each indexed item gets a
    /// link to its page, for tools that search the index directly. Empty: items get no link.
    /// </summary>
    public string ItemLinkBaseUrl { get; set; }

    /// <summary>
    /// <see cref="ItemLinkBaseUrl"/> without the web client's path, so an address copied from the browser, such as
    /// https://jellyfin.example.com/web/#/home, works too. Null when it is empty or not an http or https address.
    /// </summary>
    public string? GetItemLinkBaseUrl()
    {
        if (!Uri.TryCreate(ItemLinkBaseUrl?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        var baseUrl = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        foreach (var webClientPath in (string[])["/index.html", "/web"])
        {
            if (baseUrl.EndsWith(webClientPath, StringComparison.OrdinalIgnoreCase))
            {
                baseUrl = baseUrl[..^webClientPath.Length];
            }
        }

        return baseUrl;
    }

    /// <summary>
    /// Number of items read from the database by the last full reindex. Not shown on the config page.
    /// </summary>
    public int LastIndexedItemCount { get; set; }
}
