using Microsoft.EntityFrameworkCore;
using Rasch.Infrastructure.Outbox;

namespace Rasch.Infrastructure.Persistence;

/// <summary>
/// Base class for a module's DbContext. Each module owns exactly one PostgreSQL schema and its own outbox table;
/// modules never map, join or reference another module's tables.
/// </summary>
public abstract class ModuleDbContext : DbContext
{
    protected ModuleDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected abstract string Schema { get; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);
    }
}
