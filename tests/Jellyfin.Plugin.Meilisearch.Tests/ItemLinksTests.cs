namespace Jellyfin.Plugin.Meilisearch.Tests;

public class ItemLinksTests
{
    private static readonly Guid Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
    private readonly ItemLinks _links = new("https://jellyfin.example.com", "server1");

    // The pages jellyfin-web's own links open for each kind of item.
    [Theory]
    [InlineData("Movie", false, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Episode", false, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Person", false, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Series", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Season", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("MusicAlbum", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("MusicArtist", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("BoxSet", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Playlist", true, "details?id=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Genre", true, "list?genreId=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("MusicGenre", true, "list?musicGenreId=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Studio", true, "list?studioId=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("CollectionFolder", true, "list?parentId=0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("Folder", true, "list?parentId=0f8fad5bd9cb469fa16570867728950e")]
    public void LinksToThePageTheWebClientOpens(string type, bool isFolder, string route)
    {
        var link = _links.For(TypeHelper.JellyfinTypeMap[type], isFolder, Id);

        Assert.Equal($"https://jellyfin.example.com/web/#/{route}&serverId=server1", link);
    }
}
