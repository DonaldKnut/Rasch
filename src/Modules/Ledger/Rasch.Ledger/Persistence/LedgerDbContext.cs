using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Rasch.Infrastructure.Persistence;

namespace Rasch.Ledger.Persistence;

public sealed class LedgerDbContext : ModuleDbContext
{
    public const string SchemaName = "ledger";

    public LedgerDbContext(DbContextOptions<LedgerDbContext> options)
        : base(options)
    {
    }

    protected override string Schema => SchemaName;
}

internal sealed class LedgerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<LedgerDbContext>
{
    public LedgerDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("RASCH_DESIGN_TIME_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=rasch;Username=rasch;Password=design_time_only";

        var options = new DbContextOptionsBuilder<LedgerDbContext>();
        PersistenceExtensions.ConfigureModuleDbContext<LedgerDbContext>(options, connectionString, LedgerDbContext.SchemaName);
        return new LedgerDbContext(options.Options);
    }
}
