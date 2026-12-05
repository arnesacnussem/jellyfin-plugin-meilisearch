using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Meilisearch;
using Meilisearch.QueryParameters;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// A Meilisearch server in Docker, shared by the tests of the "Meilisearch" collection. Set MEILISEARCH_IMAGE to test
/// another version. Without Docker the tests are skipped, except on CI, where they fail.
/// </summary>
public sealed class MeilisearchFixture : IAsyncLifetime
{
    public const string MasterKey = "plugin-tests-master-key";
    private const ushort Port = 7700;

    private IContainer? _container;
    private string? _skipReason;

    public static string Image =>
        Environment.GetEnvironmentVariable("MEILISEARCH_IMAGE") is { Length: > 0 } image
            ? image
            : "getmeili/meilisearch:v1.59.0";

    public string Url { get; private set; } = string.Empty;

    public MeilisearchClient Client => new(Url, MasterKey);

    public async ValueTask InitializeAsync()
    {
        // The plugin prefers these to its configuration, so they would point the tests at another server.
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEILI_URL"))
            || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MEILI_MASTER_KEY")))
        {
            _skipReason = "MEILI_URL or MEILI_MASTER_KEY is set, which overrides the test server";
            return;
        }

        try
        {
            _container = new ContainerBuilder(Image)
                .WithEnvironment("MEILI_MASTER_KEY", MasterKey)
                .WithEnvironment("MEILI_NO_ANALYTICS", "true")
                .WithPortBinding(Port, true)
                .WithWaitStrategy(Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request => request.ForPort(Port).ForPath("/health")))
                .Build();
            await _container.StartAsync();
            Url = $"http://{_container.Hostname}:{_container.GetMappedPublicPort(Port)}";
        }
        catch (Exception e) when (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
        {
            _skipReason = $"Meilisearch could not be started in Docker: {e.Message}";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container != null)
        {
            await _container.DisposeAsync();
        }
    }

    public void SkipIfUnavailable() => Assert.SkipWhen(_skipReason != null, _skipReason ?? string.Empty);

    /// <summary>
    /// Connects the plugin to the test server, the way it connects with a saved configuration.
    /// </summary>
    public async Task<MeilisearchClientHolder> ConnectAsync(
        string indexName, string apiKey = MasterKey, Action<Config>? configure = null)
    {
        // The server name is only used without an index name.
        var holder = new MeilisearchClientHolder(NullLogger<MeilisearchClientHolder>.Instance, null!);
        var config = new Config { Url = Url, ApiKey = apiKey, IndexName = indexName };
        configure?.Invoke(config);
        await holder.Set(config);
        Assert.True(holder.Ok, holder.Status);
        return holder;
    }

    /// <summary>
    /// An indexer that checks Meilisearch tasks every 20 ms instead of every second, so a reindex takes a moment.
    /// </summary>
    public static EfCoreIndexer CreateIndexer(TestDatabase database, MeilisearchClientHolder holder) =>
        new FastIndexer(database, holder);

    public static string NewIndexName() => "test-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Waits until Meilisearch has processed every task enqueued so far. It processes tasks in order.
    /// </summary>
    public async Task WaitForTasksAsync()
    {
        var client = Client;
        var latest = (await client.GetTasksAsync(new TasksQuery { Limit = 1 })).Results.FirstOrDefault();
        if (latest != null)
        {
            await client.WaitForTaskAsync(latest.Uid, 60_000, 50);
        }
    }

    public Task PauseAsync() => _container!.PauseAsync();

    public Task UnpauseAsync() => _container!.UnpauseAsync();
}

internal sealed class FastIndexer(TestDatabase database, MeilisearchClientHolder holder)
    : EfCoreIndexer(database.Provider, holder, NullLogger<EfCoreIndexer>.Instance)
{
    protected override TimeSpan TaskPollInterval => TimeSpan.FromMilliseconds(20);
}

[CollectionDefinition("Meilisearch")]
public sealed class MeilisearchCollection : ICollectionFixture<MeilisearchFixture>;
