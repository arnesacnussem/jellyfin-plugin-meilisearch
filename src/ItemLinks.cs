using System.Collections.Frozen;

namespace Jellyfin.Plugin.Meilisearch;

/// <summary>
/// Links to items' pages in Jellyfin's web client, to the same pages the web client itself links to
/// (jellyfin-web's appRouter.getRouteUrl): genres and studios open the list of their items, other folders the list
/// of their contents, and everything else its details page.
/// </summary>
public sealed class ItemLinks(string baseUrl, string serverId)
{
    private static readonly string GenreType = TypeHelper.JellyfinTypeMap["Genre"];
    private static readonly string MusicGenreType = TypeHelper.JellyfinTypeMap["MusicGenre"];
    private static readonly string StudioType = TypeHelper.JellyfinTypeMap["Studio"];

    // Folders the web client shows on a details page rather than as a list of their contents.
    private static readonly FrozenSet<string> DetailsFolderTypes = new[]
    {
        "Playlist", "BoxSet", "MusicAlbum", "MusicArtist", "Series", "Season", "LiveTvChannel", "LiveTvProgram"
    }.Select(t => TypeHelper.JellyfinTypeMap[t]).ToFrozenSet();

    /// <param name="type">The item's full type name, as Jellyfin's database stores it.</param>
    public string For(string? type, bool isFolder, Guid id)
    {
        // The web client's own links use ids without dashes.
        var itemId = id.ToString("N");
        string route;
        if (type == GenreType)
        {
            route = "list?genreId=" + itemId;
        }
        else if (type == MusicGenreType)
        {
            route = "list?musicGenreId=" + itemId;
        }
        else if (type == StudioType)
        {
            route = "list?studioId=" + itemId;
        }
        else if (isFolder && (type == null || !DetailsFolderTypes.Contains(type)))
        {
            route = "list?parentId=" + itemId;
        }
        else
        {
            route = "details?id=" + itemId;
        }

        return $"{baseUrl}/web/#/{route}&serverId={serverId}";
    }
}
