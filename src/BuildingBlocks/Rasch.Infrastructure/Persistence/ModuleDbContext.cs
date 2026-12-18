using Microsoft.EntityFrameworkCore;
using Rasch.Infrastructure.Audit;
using Rasch.Infrastructure.Outbox;
using Rasch.SharedKernel.Domain;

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

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected abstract string Schema { get; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new AuditEntryConfiguration());
        modelBuilder.ApplyConfigurationsFromAssembly(GetType().Assembly);

        foreach (Type clrType in modelBuilder.Model.GetEntityTypes()
            .Select(entityType => entityType.ClrType)
            .Where(type => typeof(IHasDomainEvents).IsAssignableFrom(type))
            .ToList())
        {
            modelBuilder.Entity(clrType).Ignore(nameof(IHasDomainEvents.DomainEvents));
        }
    }
}
