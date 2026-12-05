using System.Collections.Immutable;
using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.Entities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// Runs the indexer's database reads against Jellyfin's schema in an in-memory SQLite database.
/// </summary>
public sealed class EfCoreIndexerTests : IDisposable
{
    private readonly TestDatabase _database = new();
    private readonly TestIndexer _indexer;

    private readonly BaseItemEntity _library;
    private readonly BaseItemEntity _folder;
    private readonly BaseItemEntity _series;
    private readonly BaseItemEntity _season;
    private readonly BaseItemEntity _episode;
    private readonly BaseItemEntity _person;
    private readonly BaseItemEntity _notIndexed;
    private readonly BaseItemEntity _missingEpisode;

    public EfCoreIndexerTests()
    {
        _indexer = new TestIndexer(_database.Provider);

        _library = _database.Add("CollectionFolder", "Shows");
        _folder = _database.Add("Folder", "shows", _library);
        _series = _database.Add("Series", "Some Show", _folder);
        _season = _database.Add("Season", "Season 1", _series);
        _episode = _database.Add("Episode", "Pilot", _season, "Video", e =>
        {
            e.Overview = "The first one";
            e.Genres = "Drama|Comedy";
            e.Path = "/media/shows/Some Show/S01E01.mkv";
            e.CommunityRating = 7.5f;
            e.Data = "{\"large\":\"serialized item\"}";
        });
        _person = _database.Add("Person", "Someone", configure: p => p.Path = "%MetadataPath%/People/S/Someone");
        _notIndexed = _database.Add("Some.Other.Type", "Other", _library);
        _missingEpisode = _database.Add("Episode", "Not Yet Here", _season, "Video", e => e.IsVirtualItem = true);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task ReadsOnlyIndexedTypes()
    {
        var items = await _indexer.Read(TypeHelper.TypeFullNames);

        Assert.Equal(
            new[] { _library, _folder, _series, _season, _episode, _person }.Select(i => i.Id.ToString()).Order(),
            items.Select(i => i.Guid).Order());
    }

    [Fact]
    public async Task LeavesOutMissingItems()
    {
        // Missing episodes are virtual items, which Jellyfin's own search leaves out too.
        var all = await _indexer.Read(TypeHelper.TypeFullNames);
        var byId = await _indexer.Read(TypeHelper.TypeFullNames, [_missingEpisode.Id, _episode.Id]);

        Assert.DoesNotContain(all, i => i.Guid == _missingEpisode.Id.ToString());
        Assert.Equal([_episode.Id.ToString()], byId.Select(i => i.Guid));
    }

    [Fact]
    public async Task MapsTheIndexedColumns()
    {
        var episode = Single(await _indexer.Read(TypeHelper.TypeFullNames), _episode);

        Assert.Equal("Pilot", episode.Name);
        Assert.Equal("The first one", episode.Overview);
        Assert.Equal(TypeHelper.JellyfinTypeMap["Episode"], episode.Type);
        Assert.Equal(_season.Id.ToString(), episode.ParentId);
        Assert.Equal("Video", episode.MediaType);
        Assert.Equal(["Drama", "Comedy"], episode.Genres!);
        Assert.Equal("/media/shows/Some Show/S01E01.mkv", episode.Path);
        Assert.Equal(7.5, episode.CommunityRating);
    }

    [Fact]
    public async Task StoresEveryAncestorIncludingTheLibrary()
    {
        var episode = Single(await _indexer.Read(TypeHelper.TypeFullNames), _episode);

        Assert.Equal(
            new[] { _season, _series, _folder, _library }.Select(i => i.Id.ToString()).Order(),
            episode.AncestorIds!.Order());
    }

    [Fact]
    public async Task ItemsWithoutAncestors_HaveNone()
    {
        var person = Single(await _indexer.Read(TypeHelper.TypeFullNames), _person);

        Assert.Null(person.AncestorIds);
    }

    [Fact]
    public async Task HidesVirtualPaths()
    {
        var person = Single(await _indexer.Read(TypeHelper.TypeFullNames), _person);

        Assert.Null(person.Path);
    }

    [Fact]
    public async Task ReadsOnlyTheRequestedIds()
    {
        var items = await _indexer.Read(TypeHelper.TypeFullNames, [_episode.Id, _person.Id, _notIndexed.Id, Guid.NewGuid()]);

        Assert.Equal(
            new[] { _episode, _person }.Select(i => i.Id.ToString()).Order(),
            items.Select(i => i.Guid).Order());
        Assert.Equal(4, Single(items, _episode).AncestorIds!.Length);
    }

    private static MeilisearchItem Single(IEnumerable<MeilisearchItem> items, BaseItemEntity entity) =>
        Assert.Single(items, i => i.Guid == entity.Id.ToString());

    private sealed class TestIndexer(IJellyfinDatabaseProvider provider) : EfCoreIndexer(
        provider,
        new MeilisearchClientHolder(NullLogger<MeilisearchClientHolder>.Instance, null!),
        NullLogger<EfCoreIndexer>.Instance)
    {
        public Task<ImmutableList<MeilisearchItem>> Read(IReadOnlySet<string> types, IReadOnlyCollection<Guid>? ids = null)
            => GetItems(types, ids);
    }
}
