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
    private MeilisearchClientHolder _holder = null!;
    private MeilisearchSearchProvider _provider = null!;

    public SearchIntegrationTests(MeilisearchFixture meilisearch)
    {
        _meilisearch = meilisearch;

        _movies = _database.Add("CollectionFolder", "Movies");
        _movie = _database.Add("Movie", "The Matrix", _database.Add("Folder", "movies", _movies), "Video");

        _shows = _database.Add("CollectionFolder", "Shows");
        _series = _database.Add("Series", "Matrix Stories", _database.Add("Folder", "shows", _shows));
        _episode = _database.Add("Episode", "Into the Matrix", _database.Add("Season", "Season 1", _series), "Video");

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

    private async Task<List<SearchResult>> Search(SearchProviderQuery query)
    {
        var results = new List<SearchResult>();
        await foreach (var result in _provider.SearchAsync(query, TestContext.Current.CancellationToken))
        {
            results.Add(result);
        }

        return results;
    }
}
