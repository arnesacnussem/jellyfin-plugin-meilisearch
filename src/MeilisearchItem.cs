namespace Jellyfin.Plugin.Meilisearch;

public record MeilisearchItem(
    string Guid,
    string? Type,
    string? ParentId,
    string? Name,
    string? Overview,
    string? OriginalTitle,
    string? SeriesName,
    int? ProductionYear,
    string[]? Artists,
    string[]? AlbumArtists,
    string[]? Genres,
    string[]? Studios,
    string[]? Tags,
    bool? IsFolder,
    double? CommunityRating,
    double? CriticRating,
    string? Path,
    string? Tagline,
    string? SortName,
    // Jellyfin's MediaType name, such as "Video" or "Audio".
    string? MediaType,
    // Every folder the item is beneath, its libraries included, so a search can be scoped to a library.
    string[]? AncestorIds,
    // The item's page in Jellyfin's web client, when a Jellyfin address is configured.
    string? Url = null
);
