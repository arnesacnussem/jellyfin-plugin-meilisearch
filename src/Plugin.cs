using System.Globalization;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Meilisearch;

// ReSharper disable once ClassNeverInstantiated.Global
public class Plugin : BasePlugin<Config>, IHasWebPages
{
    private readonly MeilisearchClientHolder _clientHolder;
    private readonly ILogger<Plugin> _logger;
    public readonly Indexer Indexer;

    private readonly object _avgLock = new();
    private double _averageSearchTime;
    private bool _hasSearchTime;

    /// <summary>
    /// Exponential moving average of recent search durations, in milliseconds.
    /// The most recent sample is weighted at 50%; this is a smoothed figure, not a mean over all searches.
    /// </summary>
    public long AverageSearchTime
    {
        get
        {
            lock (_avgLock)
            {
                return (long)Math.Round(_averageSearchTime);
            }
        }
    }

    public Plugin(
        IApplicationPaths applicationPaths,
        IXmlSerializer xmlSerializer,
        ILogger<Plugin> logger,
        MeilisearchClientHolder clientHolder,
        Indexer indexer,
        IHostApplicationLifetime hostApplicationLifetime
    ) : base(
        applicationPaths,
        xmlSerializer)
    {
        _logger = logger;
        _clientHolder = clientHolder;
        Indexer = indexer;
        Instance = this;

        hostApplicationLifetime.ApplicationStarted.Register(() => { _ = TryCreateMeilisearchClient(); });
    }

    public override string Name => "Meilisearch";
    public override Guid Id => Guid.Parse("974395db-b31d-46a2-bc86-ef9aa5ac04dd");
    public static Plugin? Instance { get; private set; }


    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(CultureInfo.InvariantCulture, "{0}.config.html",
                    GetType().Namespace)
            }
        ];
    }

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var config = (Config)configuration;
        // Typo tolerance is an index setting, applied on connecting and to every rebuilt index. Reloading applies it
        // in turn with any reindex already running, which would otherwise swap in an index with the old setting.
        // Item links are part of the documents, so a new Jellyfin address takes a reindex too.
        var skipReload = Configuration.Url == config.Url
                         && Configuration.ApiKey == config.ApiKey
                         && Configuration.IndexName == config.IndexName
                         && Configuration.GetEffectiveMinWordSizesForTypos() == config.GetEffectiveMinWordSizesForTypos()
                         && Configuration.GetItemLinkBaseUrl() == config.GetItemLinkBaseUrl();

        lock (_configurationLock)
        {
            // Written by the indexer; the config page posts back whatever value it loaded.
            config.LastIndexedItemCount = Configuration.LastIndexedItemCount;
            Configuration = config;
            SaveConfiguration(Configuration);
        }

        ConfigurationChanged?.Invoke(this, configuration);
        if (!skipReload)
        {
            // Not awaited: the reload includes a full reindex, which would hold the save request open.
            _logger.LogInformation("Configuration changed, reloading Meilisearch");
            _ = TryCreateMeilisearchClient();
        }
    }

    // Held while the configuration is replaced or the indexer saves its item count, so neither save loses the other.
    private readonly object _configurationLock = new();

    /// <summary>
    /// Saves the number of items read by the last full reindex.
    /// </summary>
    public void SaveLastIndexedItemCount(int count)
    {
        lock (_configurationLock)
        {
            if (Configuration.LastIndexedItemCount == count)
            {
                return;
            }

            Configuration.LastIndexedItemCount = count;
            SaveConfiguration();
        }
    }

    private readonly object _reloadLock = new();
    private Task? _reloadTask;
    private bool _reloadPending;

    /// <summary>
    /// Connects to Meilisearch with the current configuration and reindexes. With <paramref name="applyLatest"/>,
    /// a call made while a reload is running is applied once it has finished, with the configuration as it is
    /// then; without it, the call only waits for the running reload. The returned task completes after the reloads
    /// it waits for. Failures are logged, not thrown.
    /// </summary>
    public Task TryCreateMeilisearchClient(bool applyLatest = true)
    {
        lock (_reloadLock)
        {
            if (_reloadTask != null)
            {
                _reloadPending |= applyLatest;
                return _reloadTask;
            }

            _reloadTask = Task.Run(ReloadAsync);
            return _reloadTask;
        }
    }

    private async Task ReloadAsync()
    {
        while (true)
        {
            try
            {
                await _clientHolder.Set(Configuration);
                await Indexer.Index();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to update the Meilisearch index after connecting");
            }

            lock (_reloadLock)
            {
                if (!_reloadPending)
                {
                    _reloadTask = null;
                    return;
                }

                _reloadPending = false;
            }

            _logger.LogInformation("Reloading Meilisearch again for a change made during the last reload");
        }
    }


    public void UpdateAverageSearchTime(long searchTime)
    {
        lock (_avgLock)
        {
            _averageSearchTime = _hasSearchTime
                ? (searchTime + _averageSearchTime) / 2
                : searchTime;
            _hasSearchTime = true;
        }
    }
}
