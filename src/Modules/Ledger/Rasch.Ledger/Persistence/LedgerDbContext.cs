using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Rasch.Infrastructure.Persistence;
using Rasch.Ledger.Domain;

namespace Rasch.Ledger.Persistence;

public sealed class LedgerDbContext : ModuleDbContext
{
    public const string SchemaName = "ledger";

    public LedgerDbContext(DbContextOptions<LedgerDbContext> options)
        : base(options)
    {
    }

    internal DbSet<LedgerAccount> Accounts => Set<LedgerAccount>();

    internal DbSet<AccountBalance> AccountBalances => Set<AccountBalance>();

    internal DbSet<JournalTransaction> JournalTransactions => Set<JournalTransaction>();

    internal DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();

    internal DbSet<PendingTransfer> PendingTransfers => Set<PendingTransfer>();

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
