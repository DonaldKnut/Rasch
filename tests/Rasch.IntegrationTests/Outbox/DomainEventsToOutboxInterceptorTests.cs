using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Rasch.Infrastructure.Outbox;
using Rasch.Infrastructure.Persistence;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.SharedKernel.Domain;
using Shouldly;

namespace Rasch.IntegrationTests.Outbox;

[Collection(ApiTestGroup.Name)]
public sealed class DomainEventsToOutboxInterceptorTests
{
    private readonly RaschApiFactory _factory;

    public DomainEventsToOutboxInterceptorTests(RaschApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SaveChanges_PersistsRaisedEventsToOutboxInSameTransaction()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using SampleDbContext context = await CreateContextAsync(cancellationToken);

        var aggregate = SampleAggregate.Create("first");
        Guid eventId = aggregate.DomainEvents.Single().EventId;
        context.Aggregates.Add(aggregate);
        await context.SaveChangesAsync(cancellationToken);

        aggregate.DomainEvents.ShouldBeEmpty();
        OutboxMessage message = await context.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == eventId, cancellationToken);
        message.Type.ShouldBe(typeof(SampleCreated).FullName);
        using (var payload = System.Text.Json.JsonDocument.Parse(message.Payload))
        {
            payload.RootElement.GetProperty("name").GetString().ShouldBe("first");
            payload.RootElement.GetProperty("aggregateId").GetGuid().ShouldBe(aggregate.Id);
        }

        message.ProcessedAt.ShouldBeNull();
    }

    [Fact]
    public async Task RolledBackTransaction_LeavesNeitherStateNorOutboxMessage()
    {
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using SampleDbContext context = await CreateContextAsync(cancellationToken);

        var aggregate = SampleAggregate.Create("rolled-back");
        Guid eventId = aggregate.DomainEvents.Single().EventId;

        await using (IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken))
        {
            context.Aggregates.Add(aggregate);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
        }

        context.ChangeTracker.Clear();
        (await context.Aggregates.AnyAsync(a => a.Id == aggregate.Id, cancellationToken)).ShouldBeFalse();
        (await context.OutboxMessages.AnyAsync(m => m.Id == eventId, cancellationToken)).ShouldBeFalse();
    }

    private async Task<SampleDbContext> CreateContextAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<SampleDbContext>();
        PersistenceExtensions.ConfigureModuleDbContext<SampleDbContext>(options, _factory.PostgresConnectionString, SampleDbContext.SchemaName);
        options.AddInterceptors(new DomainEventsToOutboxInterceptor());

        var context = new SampleDbContext(options.Options);
        await SchemaLock.WaitAsync(cancellationToken);
        try
        {
            bool exists = await context.Database
                .SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = {SampleDbContext.SchemaName} AND table_name = 'aggregates') AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (!exists)
            {
                await context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(cancellationToken);
            }
        }
        finally
        {
            SchemaLock.Release();
        }

        return context;
    }

    private static readonly SemaphoreSlim SchemaLock = new(1, 1);

    internal sealed record SampleCreated(Guid AggregateId, string Name, DateTimeOffset OccurredAt) : DomainEvent(OccurredAt);

    internal sealed class SampleAggregate : AggregateRoot<Guid>
    {
        private SampleAggregate(Guid id, string name)
            : base(id)
        {
            Name = name;
        }

        public string Name { get; private set; }

        public static SampleAggregate Create(string name)
        {
            var aggregate = new SampleAggregate(Guid.CreateVersion7(), name);
            aggregate.Raise(new SampleCreated(aggregate.Id, name, DateTimeOffset.UtcNow));
            return aggregate;
        }
    }

    internal sealed class SampleDbContext : ModuleDbContext
    {
        public const string SchemaName = "interceptor_test";

        public SampleDbContext(DbContextOptions<SampleDbContext> options)
            : base(options)
        {
        }

        public DbSet<SampleAggregate> Aggregates => Set<SampleAggregate>();

        protected override string Schema => SchemaName;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<SampleAggregate>(builder =>
            {
                builder.ToTable("aggregates");
                builder.HasKey(a => a.Id);
                builder.Property(a => a.Id).ValueGeneratedNever();
                builder.Ignore(a => a.DomainEvents);
            });
        }
    }
}
