using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

public partial class IndexNameTests
{
    [Theory]
    [InlineData("Jellyfin", "Jellyfin")]
    [InlineData("My Jellyfin", "My-Jellyfin")]
    [InlineData("media_server-2", "media_server-2")]
    [InlineData("Kilian's Server", "Kilian-s-Server")]
    [InlineData("home.lan", "home-lan")]
    [InlineData("Küche", "Kuche")]
    [InlineData("Köche", "Koche")]
    [InlineData("", "jellyfin")]
    [InlineData(null, "jellyfin")]
    public void DefaultIndexName_IsTheServerNameMadeValid(string? serverName, string expected)
    {
        Assert.Equal(expected, MeilisearchClientHolder.GetDefaultIndexName(serverName));
    }

    [Theory]
    [InlineData("日本のサーバー")]
    [InlineData("Ünïcödé 🎬 server!")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j")]
    public void DefaultIndexName_IsAlwaysAValidIndexUid(string serverName)
    {
        Assert.Matches(ValidIndexUid(), MeilisearchClientHolder.GetDefaultIndexName(serverName));
    }

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex ValidIndexUid();
}
