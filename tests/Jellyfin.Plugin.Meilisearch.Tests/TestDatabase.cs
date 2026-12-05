using Jellyfin.Database.Implementations;
using Jellyfin.Database.Implementations.DbConfiguration;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Locking;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Meilisearch.Tests;

/// <summary>
/// Jellyfin's database schema in an in-memory SQLite database, for running the indexer's queries.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Dictionary<Guid, BaseItemEntity[]> _ancestors = [];

    public TestDatabase()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<JellyfinDbContext>().UseSqlite(_connection).Options;
        Provider.DbContextFactory = new ContextFactory(() =>
            new JellyfinDbContext(options, NullLogger<JellyfinDbContext>.Instance, Provider, new NoLocking()));

        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public IJellyfinDatabaseProvider Provider { get; } = new DatabaseProvider();

    public JellyfinDbContext CreateContext() => Provider.DbContextFactory!.CreateDbContext();

    /// <summary>
    /// Adds an item of the given indexed type beneath <paramref name="parent"/>, with every ancestor of the parent
    /// as its ancestors too, the way Jellyfin stores them.
    /// </summary>
    public BaseItemEntity Add(
        string type,
        string name,
        BaseItemEntity? parent = null,
        string? mediaType = null,
        Action<BaseItemEntity>? configure = null)
    {
        var item = new BaseItemEntity
        {
            Id = Guid.NewGuid(),
            Type = TypeHelper.JellyfinTypeMap.GetValueOrDefault(type, type),
            Name = name,
            ParentId = parent?.Id,
            MediaType = mediaType
        };
        configure?.Invoke(item);

        BaseItemEntity[] ancestors = parent == null ? [] : [parent, .. _ancestors[parent.Id]];
        _ancestors[item.Id] = ancestors;

        using var context = CreateContext();
        context.BaseItems.Add(item);
        foreach (var ancestor in ancestors)
        {
            // Linked by key only, so entities from earlier contexts are not attached.
            context.AncestorIds.Add(new AncestorId
            {
                ItemId = item.Id,
                ParentItemId = ancestor.Id,
                Item = null!,
                ParentItem = null!
            });
        }

        context.SaveChanges();
        return item;
    }

    public void Remove(BaseItemEntity item)
    {
        using var context = CreateContext();
        context.AncestorIds.Where(a => a.ItemId == item.Id || a.ParentItemId == item.Id).ExecuteDelete();
        context.BaseItems.Where(i => i.Id == item.Id).ExecuteDelete();
    }

    public void Rename(BaseItemEntity item, string name)
    {
        using var context = CreateContext();
        context.BaseItems.Where(i => i.Id == item.Id).ExecuteUpdate(s => s.SetProperty(i => i.Name, name));
    }

    public void MakeVirtual(BaseItemEntity item)
    {
        using var context = CreateContext();
        context.BaseItems.Where(i => i.Id == item.Id).ExecuteUpdate(s => s.SetProperty(i => i.IsVirtualItem, true));
    }

    public void Dispose() => _connection.Dispose();

    private sealed class ContextFactory(Func<JellyfinDbContext> create) : IDbContextFactory<JellyfinDbContext>
    {
        public JellyfinDbContext CreateDbContext() => create();
    }

    private sealed class NoLocking : IEntityFrameworkCoreLockingBehavior
    {
        public void Initialise(DbContextOptionsBuilder optionsBuilder)
        {
        }

        public void OnSaveChanges(JellyfinDbContext context, Action saveChanges) => saveChanges();

        public Task OnSaveChangesAsync(JellyfinDbContext context, Func<Task> saveChanges) => saveChanges();
    }

    private sealed class DatabaseProvider : IJellyfinDatabaseProvider
    {
        public IDbContextFactory<JellyfinDbContext>? DbContextFactory { get; set; }

        public void Initialise(DbContextOptionsBuilder options, DatabaseConfigurationOptions databaseConfiguration)
        {
        }

        public void OnModelCreating(ModelBuilder modelBuilder)
        {
        }

        public void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
        }

        public Task RunScheduledOptimisation(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RunShutdownTask(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string> MigrationBackupFast(CancellationToken cancellationToken) => Task.FromResult(string.Empty);

        public Task RestoreBackupFast(string key, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task DeleteBackup(string key) => Task.CompletedTask;

        public Task PurgeDatabase(JellyfinDbContext dbContext, IEnumerable<string>? tableNames) => Task.CompletedTask;
    }
}
