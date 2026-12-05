using System.Collections.Immutable;
using Jellyfin.Database.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Meilisearch;

public class EfCoreIndexer(
    IJellyfinDatabaseProvider dbProvider,
    MeilisearchClientHolder clientHolder,
    ILogger<EfCoreIndexer> logger
) : Indexer(clientHolder, logger)
{
    protected override async Task<ImmutableList<MeilisearchItem>> GetItems(
        IReadOnlySet<string> includedTypes, IReadOnlyCollection<Guid>? ids = null)
    {
        await using var context = await dbProvider.DbContextFactory!.CreateDbContextAsync();

        // Virtual items, such as missing episodes and seasons, are left out, as Jellyfin's own search leaves them out.
        var query = context.BaseItems
            .AsNoTracking()
            .Where(x => x.Type != null && includedTypes.Contains(x.Type) && !x.IsVirtualItem);

        // Read apart from the items: joined in, every item's columns would come back once per ancestor.
        var ancestorQuery = context.AncestorIds
            .AsNoTracking()
            .Where(a => a.Item.Type != null && includedTypes.Contains(a.Item.Type) && !a.Item.IsVirtualItem);

        if (ids != null)
        {
            query = query.Where(x => ids.Contains(x.Id));
            ancestorQuery = ancestorQuery.Where(a => ids.Contains(a.ItemId));
        }

        // Most links point to the same few folders and libraries, so each id is made into a string once.
        var ancestorIdStrings = new Dictionary<Guid, string>();
        var ancestors = new Dictionary<Guid, List<string>>();
        await foreach (var link in ancestorQuery.Select(a => new { a.ItemId, a.ParentItemId }).AsAsyncEnumerable())
        {
            if (!ancestors.TryGetValue(link.ItemId, out var parents))
            {
                parents = [];
                ancestors[link.ItemId] = parents;
            }

            if (!ancestorIdStrings.TryGetValue(link.ParentItemId, out var parentId))
            {
                parentId = link.ParentItemId.ToString();
                ancestorIdStrings[link.ParentItemId] = parentId;
            }

            parents.Add(parentId);
        }

        // Only the indexed columns: whole entities carry the serialized item, which is most of a row.
        var rows = query.Select(x => new ItemRow
        {
            Id = x.Id,
            Type = x.Type,
            ParentId = x.ParentId,
            Name = x.Name,
            Overview = x.Overview,
            OriginalTitle = x.OriginalTitle,
            SeriesName = x.SeriesName,
            Studios = x.Studios,
            Genres = x.Genres,
            Tags = x.Tags,
            CommunityRating = x.CommunityRating,
            ProductionYear = x.ProductionYear,
            Path = x.Path,
            Artists = x.Artists,
            AlbumArtists = x.AlbumArtists,
            CriticRating = x.CriticRating,
            IsFolder = x.IsFolder,
            Tagline = x.Tagline,
            SortName = x.SortName,
            MediaType = x.MediaType
        });

        var links = ClientHolder.GetItemLinks();
        var items = ImmutableList.CreateBuilder<MeilisearchItem>();
        await foreach (var row in rows.AsAsyncEnumerable())
        {
            items.Add(ToMeilisearchItem(row, ancestors.GetValueOrDefault(row.Id), links));
        }

        return items.ToImmutable();
    }

    private static MeilisearchItem ToMeilisearchItem(ItemRow item, List<string>? ancestorIds, ItemLinks? links)
    {
        return new MeilisearchItem(
            Guid: item.Id.ToString(),
            Type: item.Type,
            ParentId: item.ParentId.ToString(),
            Name: item.Name,
            Overview: item.Overview,
            OriginalTitle: item.OriginalTitle,
            SeriesName: item.SeriesName,
            Studios: item.Studios?.Split('|'),
            Genres: item.Genres?.Split('|'),
            Tags: item.Tags?.Split('|'),
            CommunityRating: item.CommunityRating,
            ProductionYear: item.ProductionYear,
            Path: string.IsNullOrEmpty(item.Path) || item.Path[0] != '%' ? item.Path : null,
            Artists: item.Artists?.Split('|'),
            AlbumArtists: item.AlbumArtists?.Split('|'),
            CriticRating: item.CriticRating,
            IsFolder: item.IsFolder,
            Tagline: item.Tagline,
            SortName: item.SortName,
            MediaType: item.MediaType,
            AncestorIds: ancestorIds?.ToArray(),
            Url: links?.For(item.Type, item.IsFolder, item.Id)
        );
    }

    private sealed class ItemRow
    {
        public Guid Id { get; init; }
        public string? Type { get; init; }
        public Guid? ParentId { get; init; }
        public string? Name { get; init; }
        public string? Overview { get; init; }
        public string? OriginalTitle { get; init; }
        public string? SeriesName { get; init; }
        public string? Studios { get; init; }
        public string? Genres { get; init; }
        public string? Tags { get; init; }
        public float? CommunityRating { get; init; }
        public int? ProductionYear { get; init; }
        public string? Path { get; init; }
        public string? Artists { get; init; }
        public string? AlbumArtists { get; init; }
        public float? CriticRating { get; init; }
        public bool IsFolder { get; init; }
        public string? Tagline { get; init; }
        public string? SortName { get; init; }
        public string? MediaType { get; init; }
    }
}
