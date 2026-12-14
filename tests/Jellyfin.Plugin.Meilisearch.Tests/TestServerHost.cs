using System.Reflection;
using MediaBrowser.Controller;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// A Jellyfin server host that answers only what the plugin reads: its id and its name.
/// </summary>
public class TestServerHost : DispatchProxy
{
    public const string SystemId = "0123456789abcdef0123456789abcdef";
    public const string FriendlyName = "Test Server";

    public static IServerApplicationHost Create() => Create<IServerApplicationHost, TestServerHost>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod?.Name switch
    {
        "get_SystemId" => SystemId,
        "get_FriendlyName" => FriendlyName,
        _ => throw new NotSupportedException($"The test server host does not answer {targetMethod?.Name}")
    };
}
