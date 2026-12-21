using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Jellyfin.Database.Implementations.Entities;
using Meilisearch;
using Meilisearch.QueryParameters;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// Full reindexes, updates and removals against a real Meilisearch server.
/// </summary>
[Collection("Meilisearch")]
public sealed class IndexerIntegrationTests : IAsyncLifetime
{
    private readonly MeilisearchFixture _meilisearch;
    private readonly TestDatabase _database = new();
    private readonly string _indexName = MeilisearchFixture.NewIndexName();
    private readonly BaseItemEntity _library;
    private readonly BaseItemEntity _movie;
    private readonly BaseItemEntity _person;
    private MeilisearchClientHolder _holder = null!;
    private EfCoreIndexer _indexer = null!;

    public IndexerIntegrationTests(MeilisearchFixture meilisearch)
    {
        _meilisearch = meilisearch;
        _library = _database.Add("CollectionFolder", "Movies");
        _movie = _database.Add("Movie", "The Matrix", _library, "Video");
        _person = _database.Add("Person", "Keanu Reeves");
    }

    public async ValueTask InitializeAsync()
    {
        _meilisearch.SkipIfUnavailable();
        _holder = await _meilisearch.ConnectAsync(_indexName);
        _indexer = MeilisearchFixture.CreateIndexer(_database, _holder);
    }

    public ValueTask DisposeAsync()
    {
        _database.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task FullReindex_WritesEveryItem()
    {
        await _indexer.Index();

        Assert.Equal(Ids(_library, _movie, _person), await DocumentIds());
        Assert.Equal("3", _indexer.Status["Items"]);
        Assert.Equal("3", _indexer.Status["Documents"]);
    }

    [Fact]
    public async Task FullReindex_AppliesTheIndexSettings()
    {
        await _indexer.Index();

        var filterable = (await _meilisearch.Client.Index(_indexName).GetFilterableAttributesAsync(
            TestContext.Current.CancellationToken)).Select(a => a.Attribute).ToList();
        Assert.Contains("ancestorIds", filterable);
        Assert.Contains("mediaType", filterable);
        Assert.Contains("type", filterable);

        var typoTolerance = await _meilisearch.Client.Index(_indexName).GetTypoToleranceAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal(5, typoTolerance.MinWordSizeForTypos.OneTypo);
        Assert.Equal(9, typoTolerance.MinWordSizeForTypos.TwoTypos);
    }

    [Fact]
    public async Task FullReindex_KeepsTheConfiguredTypoTolerance()
    {
        // The rebuilt index replaces the live one, so it needs the setting too, not just the index connected to.
        var holder = await _meilisearch.ConnectAsync(_indexName, configure: c =>
        {
            c.MinWordSizeForOneTypo = 3;
            c.MinWordSizeForTwoTypos = 7;
        });

        await MeilisearchFixture.CreateIndexer(_database, holder).Index();

        var typoTolerance = await _meilisearch.Client.Index(_indexName).GetTypoToleranceAsync(
            TestContext.Current.CancellationToken);
        Assert.Equal(3, typoTolerance.MinWordSizeForTypos.OneTypo);
        Assert.Equal(7, typoTolerance.MinWordSizeForTypos.TwoTypos);
    }

    [Fact]
    public async Task Documents_LinkToTheItemPage_WhenAJellyfinUrlIsSet()
    {
        var holder = await _meilisearch.ConnectAsync(_indexName, configure: c =>
            c.ItemLinkBaseUrl = "https://jellyfin.example.com/web/#/home");
        await MeilisearchFixture.CreateIndexer(_database, holder).Index();

        var hit = Assert.Single((await SearchAsync("matrix")).Hits);
        Assert.Equal(
            $"https://jellyfin.example.com/web/#/details?id={_movie.Id:N}&serverId={TestServerHost.SystemId}",
            hit.Url);
    }

    [Fact]
    public async Task Documents_HaveNoLink_ByDefault()
    {
        await _indexer.Index();

        Assert.Null(Assert.Single((await SearchAsync("matrix")).Hits).Url);
    }

    [Fact]
    public async Task FullReindex_RemovesDocumentsOfDeletedItems()
    {
        await _indexer.Index();
        _database.Remove(_movie);

        await _indexer.Index();

        Assert.Equal(Ids(_library, _person), await DocumentIds());
    }

    [Fact]
    public async Task FullReindex_LeavesNoTemporaryIndex()
    {
        await _indexer.Index();
        await _meilisearch.WaitForTasksAsync();

        var error = await Assert.ThrowsAsync<MeilisearchApiError>(() =>
            _meilisearch.Client.GetIndexAsync(_indexName + "_rebuild", TestContext.Current.CancellationToken));
        Assert.Equal("index_not_found", error.Code);
    }

    [Fact]
    public async Task FullReindex_WithoutIndexActions_AddsWithoutRemoving()
    {
        // A key that may write documents and settings, but not create, delete or swap indexes.
        var key = await _meilisearch.Client.CreateKeyAsync(new Key
        {
            Actions = [KeyAction.DocumentsAll, KeyAction.SettingsAll, KeyAction.IndexesGet, KeyAction.TasksGet,
                KeyAction.Search, KeyAction.StatsGet],
            Indexes = [_indexName],
            ExpiresAt = null
        }, TestContext.Current.CancellationToken);
        await _indexer.Index();
        _database.Remove(_movie);
        var newMovie = _database.Add("Movie", "The Matrix Reloaded", _library, "Video");

        // KeyUid holds the key itself (the "key" field); Uid is its id.
        var restricted = await _meilisearch.ConnectAsync(_indexName, key.KeyUid);
        await MeilisearchFixture.CreateIndexer(_database, restricted).Index();

        // The new item is indexed; the deleted one stays until a rebuild is possible.
        Assert.Equal(Ids(_library, _movie, _person, newMovie), await DocumentIds());
    }

    [Fact]
    public async Task Update_IndexesChangedAndNewItems()
    {
        await _indexer.Index();
        _database.Rename(_movie, "The Matrix (1999)");
        var newMovie = _database.Add("Movie", "The Matrix Reloaded", _library, "Video");

        var count = await _indexer.Update([_movie.Id, newMovie.Id]);
        await _meilisearch.WaitForTasksAsync();

        Assert.Equal(2, count);
        Assert.Equal(Ids(_library, _movie, _person, newMovie), await DocumentIds());
        var renamed = await _meilisearch.Client.Index(_indexName).GetDocumentAsync<Document>(
            _movie.Id.ToString(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("The Matrix (1999)", renamed.Name);
    }

    [Fact]
    public async Task Update_SkipsItemsThatAreNotInTheDatabase()
    {
        await _indexer.Index();

        var count = await _indexer.Update([Guid.NewGuid()]);

        Assert.Equal(0, count);
    }

    [Fact]
    public async Task Update_RemovesItemsThatBecameMissing()
    {
        await _indexer.Index();
        // As when a movie's file is deleted and Jellyfin keeps it as a missing item.
        _database.MakeVirtual(_movie);

        var count = await _indexer.Update([_movie.Id]);
        await _meilisearch.WaitForTasksAsync();

        Assert.Equal(0, count);
        Assert.Equal(Ids(_library, _person), await DocumentIds());
    }

    [Fact]
    public async Task UpdateDuringReindex_ItemThatBecameMissing_IsNotWrittenBack()
    {
        var indexer = new PausingIndexer(_database, _holder);
        var reindex = indexer.Index();
        await indexer.ReadAllItems.Task.WaitAsync(TestContext.Current.CancellationToken);

        // The reindex has read the movie; it now becomes missing, and its update goes to the old index.
        _database.MakeVirtual(_movie);
        await indexer.Update([_movie.Id]);
        indexer.Resume.SetResult();
        await reindex;
        await _meilisearch.WaitForTasksAsync();

        Assert.Equal(Ids(_library, _person), await DocumentIds());
    }

    [Fact]
    public async Task UpdateDuringReindex_IsNotOverwrittenByTheOlderRead()
    {
        var indexer = new PausingIndexer(_database, _holder);
        var reindex = indexer.Index();
        await indexer.ReadAllItems.Task.WaitAsync(TestContext.Current.CancellationToken);

        _database.Rename(_movie, "The Matrix (1999)");
        await indexer.Update([_movie.Id]);
        indexer.Resume.SetResult();
        await reindex;
        await _meilisearch.WaitForTasksAsync();

        var movie = await _meilisearch.Client.Index(_indexName).GetDocumentAsync<Document>(
            _movie.Id.ToString(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("The Matrix (1999)", movie.Name);
    }

    [Fact]
    public async Task Remove_DeletesDocuments()
    {
        await _indexer.Index();

        await _indexer.Remove([_movie.Id.ToString()]);
        await _meilisearch.WaitForTasksAsync();

        Assert.Equal(Ids(_library, _person), await DocumentIds());
    }

    [Fact]
    public async Task Changes_FailWhenNotConnected()
    {
        _holder.Unset();

        await Assert.ThrowsAsync<InvalidOperationException>(() => _indexer.Update([_movie.Id]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _indexer.Remove([_movie.Id.ToString()]));
    }

    private static string[] Ids(params BaseItemEntity[] items) => [.. items.Select(i => i.Id.ToString()).Order()];

    private Task<ISearchable<Document>> SearchAsync(string query) =>
        _meilisearch.Client.Index(_indexName).SearchAsync<Document>(
            query, cancellationToken: TestContext.Current.CancellationToken);

    private async Task<string[]> DocumentIds()
    {
        var documents = await _meilisearch.Client.Index(_indexName).GetDocumentsAsync<Document>(
            new DocumentsQuery { Limit = 1000 }, TestContext.Current.CancellationToken);
        return [.. documents.Results.Select(d => d.Guid).Order()];
    }

    /// <summary>
    /// Pauses a full reindex right after it has read every item, until <see cref="Resume"/> is set.
    /// </summary>
    private sealed class PausingIndexer(TestDatabase database, MeilisearchClientHolder holder)
        : EfCoreIndexer(database.Provider, holder, NullLogger<EfCoreIndexer>.Instance)
    {
        public TaskCompletionSource ReadAllItems { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override TimeSpan TaskPollInterval => TimeSpan.FromMilliseconds(20);

        protected override async Task<ImmutableList<MeilisearchItem>> GetItems(
            IReadOnlySet<string> includedTypes, IReadOnlyCollection<Guid>? ids = null)
        {
            var items = await base.GetItems(includedTypes, ids);
            if (ids == null)
            {
                ReadAllItems.TrySetResult();
                await Resume.Task;
            }

            return items;
        }
    }

    private sealed class Document
    {
        [JsonPropertyName("guid")]
        public string Guid { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("url")]
        public string? Url { get; set; }
    }
}
