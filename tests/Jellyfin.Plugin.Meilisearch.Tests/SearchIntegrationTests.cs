using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Controller.Library;
using Meilisearch;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// Searches through the plugin's search provider against a real Meilisearch server.
/// </summary>
[Collection("Meilisearch")]
public sealed class SearchIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchFixture _meilisearch;
    private readonly TestDatabase _database = new();
    private readonly string _indexName = MeilisearchFixture.NewIndexName();

    private readonly BaseItemEntity _movies;
    private readonly BaseItemEntity _shows;
    private readonly BaseItemEntity _movie;
    private readonly BaseItemEntity _series;
    private readonly BaseItemEntity _episode;
    private readonly BaseItemEntity _song;
    private readonly BaseItemEntity _person;
    private readonly BaseItemEntity _missingEpisode;
    private readonly BaseItemEntity _harryPotter;
    private MeilisearchClientHolder _holder = null!;
    private MeilisearchSearchProvider _provider = null!;

    public SearchIntegrationTests(MeilisearchFixture meilisearch)
    {
        _meilisearch = meilisearch;

        _movies = _database.Add("CollectionFolder", "Movies");
        var movieFolder = _database.Add("Folder", "movies", _movies);
        _movie = _database.Add("Movie", "The Matrix", movieFolder, "Video");
        _harryPotter = _database.Add("Movie", "Harry Potter", movieFolder, "Video");

        _shows = _database.Add("CollectionFolder", "Shows");
        _series = _database.Add("Series", "Matrix Stories", _database.Add("Folder", "shows", _shows));
        var season = _database.Add("Season", "Season 1", _series);
        _episode = _database.Add("Episode", "Into the Matrix", season, "Video");
        _missingEpisode = _database.Add("Episode", "Beyond the Matrix", season, "Video", e => e.IsVirtualItem = true);

        var music = _database.Add("CollectionFolder", "Music");
        _song = _database.Add("Audio", "Matrix Theme", _database.Add("Folder", "music", music), "Audio");

        _person = _database.Add("Person", "Keanu Reeves", configure: p => p.Overview = "Best known for The Matrix");
    }

    public async ValueTask InitializeAsync()
    {
        _meilisearch.SkipIfUnavailable();
        _holder = await _meilisearch.ConnectAsync(_indexName);
        await MeilisearchFixture.CreateIndexer(_database, _holder).Index();
        _provider = new MeilisearchSearchProvider(_holder, NullLogger<MeilisearchSearchProvider>.Instance);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FindsMatchesOfEveryType()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "matrix" });

        Assert.Equal(Ids(_movie, _series, _episode, _song, _person), results.Select(r => r.ItemId).Order());
    }

    [Fact]
    public async Task ToleratesTypos()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "matrx", IncludeItemTypes = [BaseItemKind.Movie] });

        Assert.Equal(_movie.Id, Assert.Single(results).ItemId);
    }

    [Fact]
    public async Task MissingEpisodes_AreNotFound()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "beyond the matrix" });

        Assert.DoesNotContain(results, r => r.ItemId == _missingEpisode.Id);
    }

    [Fact]
    public async Task ShortWordTypos_DoNotMatchByDefault()
    {
        // "hary" has four letters; Meilisearch allows a typo from five.
        var results = await Search(new SearchProviderQuery { SearchTerm = "hary", IncludeItemTypes = [BaseItemKind.Movie] });

        Assert.Empty(results);
    }

    [Fact]
    public async Task ShortWordTypos_MatchWithALowerMinimumWordSize()
    {
        var holder = await _meilisearch.ConnectAsync(MeilisearchFixture.NewIndexName(), configure: c =>
            c.MinWordSizeForOneTypo = 4);
        await MeilisearchFixture.CreateIndexer(_database, holder).Index();
        var provider = new MeilisearchSearchProvider(holder, NullLogger<MeilisearchSearchProvider>.Instance);

        var results = await Search(
            new SearchProviderQuery { SearchTerm = "hary", IncludeItemTypes = [BaseItemKind.Movie] }, provider);

        Assert.Equal(_harryPotter.Id, Assert.Single(results).ItemId);
    }

    [Fact]
    public async Task ScoresFromZeroToHundred_BestFirst()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "the matrix" });

        Assert.All(results, r => Assert.InRange(r.Score, 0f, 100f));
        Assert.Equal(results.Select(r => r.Score).OrderDescending(), results.Select(r => r.Score));
        Assert.Equal(_movie.Id, results[0].ItemId);
    }

    [Fact]
    public async Task ReturnsAtMostTheLimit()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "matrix", Limit = 2 });

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task LibraryScope_FindsItemsNestedAnyDepth()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "matrix", ParentId = _shows.Id });

        // The episode is beneath a season, a series and a folder.
        Assert.Equal(Ids(_series, _episode), results.Select(r => r.ItemId).Order());
    }

    [Fact]
    public async Task MediaType_NarrowsTheItemTypes()
    {
        var video = await Search(new SearchProviderQuery
        {
            SearchTerm = "matrix",
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series, BaseItemKind.Episode],
            MediaTypes = [MediaType.Video]
        });
        var audio = await Search(new SearchProviderQuery
        {
            SearchTerm = "matrix",
            IncludeItemTypes = [BaseItemKind.Movie],
            MediaTypes = [MediaType.Audio]
        });

        // A series has no media type of its own, so it is not a video.
        Assert.Equal(Ids(_movie, _episode), video.Select(r => r.ItemId).Order());
        Assert.Empty(audio);
    }

    [Fact]
    public async Task ExcludedTypes_AreLeftOut()
    {
        var results = await Search(new SearchProviderQuery
        {
            SearchTerm = "matrix",
            ExcludeItemTypes = [BaseItemKind.Person, BaseItemKind.Audio]
        });

        Assert.Equal(Ids(_movie, _series, _episode), results.Select(r => r.ItemId).Order());
    }

    [Fact]
    public async Task UnindexedTypesAlone_FindNothing()
    {
        var results = await Search(new SearchProviderQuery { SearchTerm = "matrix", IncludeItemTypes = [BaseItemKind.Recording] });

        Assert.Empty(results);
    }

    [Fact]
    public async Task FailedSearch_IsReported()
    {
        // As on an index whose settings have not been updated yet: the parent filter is not allowed.
        var index = _meilisearch.Client.Index(_indexName);
        await index.UpdateFilterableAttributesAsync(["type"], TestContext.Current.CancellationToken);
        await _meilisearch.WaitForTasksAsync();

        // Thrown, not empty, so Jellyfin answers from its own database instead of showing no results.
        await Assert.ThrowsAsync<MeilisearchApiError>(() =>
            Search(new SearchProviderQuery { SearchTerm = "matrix", ParentId = _shows.Id }));
    }

    [Fact]
    public async Task SlowSearch_TimesOutAndPausesMeilisearch()
    {
        await _meilisearch.PauseAsync();
        try
        {
            await Assert.ThrowsAsync<TimeoutException>(() =>
                Search(new SearchProviderQuery { SearchTerm = "matrix" }));
        }
        finally
        {
            await _meilisearch.UnpauseAsync();
        }

        // Searches skip Meilisearch for a while instead of each waiting for the timeout.
        Assert.False(_provider.CanSearch(new SearchProviderQuery { SearchTerm = "matrix" }));
    }

    [Fact]
    public async Task NotConnected_CannotSearch()
    {
        _holder.Unset();

        Assert.False(_provider.CanSearch(new SearchProviderQuery { SearchTerm = "matrix" }));
        Assert.Empty(await Search(new SearchProviderQuery { SearchTerm = "matrix" }));
    }

    private static Guid[] Ids(params BaseItemEntity[] items) => [.. items.Select(i => i.Id).Order()];

    private async Task<List<SearchResult>> Search(SearchProviderQuery query, MeilisearchSearchProvider? provider = null)
    {
        var results = new List<SearchResult>();
        await foreach (var result in (provider ?? _provider).SearchAsync(query, TestContext.Current.CancellationToken))
        {
            results.Add(result);
        }

        return results;
    }
}
