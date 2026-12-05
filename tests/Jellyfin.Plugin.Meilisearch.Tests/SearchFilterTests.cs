using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.Meilisearch.Tests;

public class SearchFilterTests
{
    private static readonly Guid Library = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static string Type(string key) => $"type = \"{TypeHelper.JellyfinTypeMap[key]}\"";

    private static string? Filter(SearchProviderQuery query) =>
        MeilisearchSearchProvider.BuildFilter(query, MeilisearchSearchProvider.ResolveIncludeTypes(query));

    [Fact]
    public void NoConstraints_NoFilter()
    {
        Assert.Null(Filter(new SearchProviderQuery { SearchTerm = "x" }));
    }

    [Fact]
    public void IncludedTypes_AreJoinedWithOr()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series]
        });

        Assert.Equal($"({Type("Movie")} OR {Type("Series")})", filter);
    }

    [Fact]
    public void ExcludedTypes_ApplyWhenNoTypesAreIncluded()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            ExcludeItemTypes = [BaseItemKind.Year, BaseItemKind.Person]
        });

        Assert.Equal(
            $"type != \"{TypeHelper.JellyfinTypeMap["Year"]}\" AND type != \"{TypeHelper.JellyfinTypeMap["Person"]}\"",
            filter);
    }

    [Fact]
    public void ExcludedTypes_AreIgnoredWhenTypesAreIncluded()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.Movie],
            ExcludeItemTypes = [BaseItemKind.Person]
        });

        Assert.Equal($"({Type("Movie")})", filter);
    }

    [Fact]
    public void MediaTypes_NarrowIncludedTypes()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.Movie],
            MediaTypes = [MediaType.Video]
        });

        // Both conditions must hold, not either.
        Assert.Equal($"({Type("Movie")}) AND (mediaType = \"Video\")", filter);
    }

    [Fact]
    public void MediaTypes_AloneFilterOnMediaType()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            MediaTypes = [MediaType.Audio, MediaType.Book]
        });

        Assert.Equal("(mediaType = \"Audio\" OR mediaType = \"Book\")", filter);
    }

    [Fact]
    public void ParentId_ScopesToEverythingBeneathIt()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.Episode],
            ParentId = Library
        });

        Assert.Equal($"({Type("Episode")}) AND ancestorIds = \"{Library}\"", filter);
    }

    [Fact]
    public void EmptyParentId_IsIgnored()
    {
        Assert.Null(Filter(new SearchProviderQuery { SearchTerm = "x", ParentId = Guid.Empty }));
    }

    [Fact]
    public void ParentId_IsLeftToJellyfinForArtistsAlone()
    {
        // Artists are not stored beneath a library; Jellyfin narrows them to the parent itself.
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.MusicArtist],
            ParentId = Library
        });

        Assert.Equal($"({Type("MusicArtist")})", filter);
    }

    [Fact]
    public void ParentId_AppliesToArtistsWithOtherTypes()
    {
        var filter = Filter(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.MusicArtist, BaseItemKind.MusicAlbum],
            ParentId = Library
        });

        Assert.EndsWith($"AND ancestorIds = \"{Library}\"", filter);
    }

    [Fact]
    public void ResolveIncludeTypes_NullWhenAnyTypeMayMatch()
    {
        Assert.Null(MeilisearchSearchProvider.ResolveIncludeTypes(new SearchProviderQuery { SearchTerm = "x" }));
    }

    [Fact]
    public void ResolveIncludeTypes_EmptyWhenOnlyUnindexedTypesAreRequested()
    {
        var types = MeilisearchSearchProvider.ResolveIncludeTypes(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.Recording, BaseItemKind.Program]
        });

        Assert.NotNull(types);
        Assert.Empty(types);
    }

    [Fact]
    public void ResolveIncludeTypes_DropsUnindexedAndDuplicateTypes()
    {
        // TvChannel and LiveTvChannel are the same indexed type.
        var types = MeilisearchSearchProvider.ResolveIncludeTypes(new SearchProviderQuery
        {
            SearchTerm = "x",
            IncludeItemTypes = [BaseItemKind.TvChannel, BaseItemKind.LiveTvChannel, BaseItemKind.Recording]
        });

        Assert.Equal([TypeHelper.JellyfinTypeMap["LiveTvChannel"]], types);
    }

    [Fact]
    public void PeopleAlone_SearchOnlyNameFields()
    {
        var attributes = MeilisearchSearchProvider.ResolveAttributesToSearchOn([TypeHelper.JellyfinTypeMap["Person"]]);

        Assert.NotNull(attributes);
        Assert.DoesNotContain("overview", attributes);
        Assert.Contains("name", attributes);
    }

    [Fact]
    public void PeopleWithOtherTypes_SearchAllFields()
    {
        Assert.Null(MeilisearchSearchProvider.ResolveAttributesToSearchOn(
            [TypeHelper.JellyfinTypeMap["Person"], TypeHelper.JellyfinTypeMap["Movie"]]));
        Assert.Null(MeilisearchSearchProvider.ResolveAttributesToSearchOn(null));
    }
}
