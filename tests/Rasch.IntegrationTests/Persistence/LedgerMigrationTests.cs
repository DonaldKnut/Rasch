using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rasch.IntegrationTests.Infrastructure;
using Rasch.Ledger.Persistence;
using Shouldly;

namespace Rasch.IntegrationTests.Persistence;

[Collection(ApiTestGroup.Name)]
public sealed class LedgerMigrationTests
{
    private readonly RaschApiFactory _factory;

    public LedgerMigrationTests(RaschApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Startup_AppliesAllLedgerMigrationsIntoTheLedgerSchema()
    {
        _ = _factory.Server;
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        LedgerDbContext context = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ShouldBeEmpty();
        (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ShouldNotBeEmpty();

        List<string> tables = await context.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'ledger'")
            .ToListAsync(cancellationToken);

        tables.ShouldContain("outbox_messages");
        tables.ShouldContain("__ef_migrations_history");
    }
}
