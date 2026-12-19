using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rasch.Infrastructure.Persistence;
using Rasch.Transactions.Domain;

namespace Rasch.Transactions.Persistence;

public sealed class TransactionsDbContext : ModuleDbContext
{
    public const string SchemaName = "transactions";

    public TransactionsDbContext(DbContextOptions<TransactionsDbContext> options)
        : base(options)
    {
    }

    internal DbSet<Transaction> Transactions => Set<Transaction>();

    internal DbSet<StateTransition> StateTransitions => Set<StateTransition>();

    internal DbSet<ProviderAttempt> ProviderAttempts => Set<ProviderAttempt>();

    internal DbSet<FeeSchedule> FeeSchedules => Set<FeeSchedule>();

    protected override string Schema => SchemaName;
}

internal static class TransactionConstraintNames
{
    public const string IdempotencyKeyUnique = "ux_transactions_business_id_idempotency_key";
    public const string ReferenceUnique = "ux_transactions_business_id_reference";
    public const string ExternalReferenceUnique = "ux_transactions_provider_external_reference";
    public const string FeeScheduleUnique = "ux_fee_schedules_business_id_kind_currency_code";
}

internal sealed class TransactionsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<TransactionsDbContext>
{
    public TransactionsDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable("RASCH_DESIGN_TIME_POSTGRES")
            ?? "Host=localhost;Port=5432;Database=rasch;Username=rasch;Password=design_time_only";

        var options = new DbContextOptionsBuilder<TransactionsDbContext>();
        PersistenceExtensions.ConfigureModuleDbContext<TransactionsDbContext>(options, connectionString, TransactionsDbContext.SchemaName);
        return new TransactionsDbContext(options.Options);
    }
}

internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("transactions", t =>
        {
            t.HasCheckConstraint("ck_transactions_amount_positive", "amount_minor > 0");
            t.HasCheckConstraint("ck_transactions_fee_non_negative", "fee_minor >= 0");
            t.HasCheckConstraint(
                "ck_transactions_payout_fields",
                "kind <> 'Payout' OR (idempotency_key IS NOT NULL AND request_hash IS NOT NULL AND destination_bank_code IS NOT NULL AND destination_account_number IS NOT NULL)");
            t.HasCheckConstraint("ck_transactions_collection_fields", "kind <> 'Collection' OR (external_reference IS NOT NULL AND fee_minor <= amount_minor)");
        });
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.CurrencyCode).HasMaxLength(10).IsRequired();
        builder.Property(t => t.Reference).HasMaxLength(Transaction.MaxReferenceLength).IsRequired();
        builder.Property(t => t.IdempotencyKey).HasMaxLength(Transaction.MaxIdempotencyKeyLength);
        builder.Property(t => t.RequestHash).HasMaxLength(64).IsFixedLength();
        builder.Property(t => t.DestinationBankCode).HasMaxLength(20);
        builder.Property(t => t.DestinationAccountNumber).HasMaxLength(34);
        builder.Property(t => t.DestinationAccountName).HasMaxLength(200);
        builder.Property(t => t.Narration).HasMaxLength(Transaction.MaxNarrationLength);
        builder.Property(t => t.Provider).HasMaxLength(Transaction.MaxProviderLength).IsRequired();
        builder.Property(t => t.ExternalReference).HasMaxLength(Transaction.MaxExternalReferenceLength);
        builder.Property(t => t.AttentionReason).HasMaxLength(Transaction.MaxFailureMessageLength);
        builder.Property(t => t.FailureCode).HasMaxLength(Transaction.MaxCodeLength);
        builder.Property(t => t.FailureMessage).HasMaxLength(Transaction.MaxFailureMessageLength);
        builder.Property<uint>("xmin").IsRowVersion();

        builder.Ignore(t => t.Currency);
        builder.Ignore(t => t.Amount);
        builder.Ignore(t => t.Fee);
        builder.Ignore(t => t.Gross);
        builder.Ignore(t => t.Net);
        builder.Ignore(t => t.CurrentAttempt);

        builder.HasMany(t => t.History).WithOne().HasForeignKey(h => h.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(t => t.History).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(t => t.Attempts).WithOne().HasForeignKey(a => a.TransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(t => t.Attempts).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(t => new { t.BusinessId, t.IdempotencyKey })
            .IsUnique()
            .HasFilter("idempotency_key IS NOT NULL")
            .HasDatabaseName(TransactionConstraintNames.IdempotencyKeyUnique);
        builder.HasIndex(t => new { t.BusinessId, t.Reference }).IsUnique().HasDatabaseName(TransactionConstraintNames.ReferenceUnique);
        builder.HasIndex(t => new { t.Provider, t.ExternalReference })
            .IsUnique()
            .HasFilter("external_reference IS NOT NULL")
            .HasDatabaseName(TransactionConstraintNames.ExternalReferenceUnique);
        builder.HasIndex(t => t.NextActionAt).HasFilter("next_action_at IS NOT NULL");
        builder.HasIndex(t => new { t.BusinessId, t.CreatedAt });
        builder.HasIndex(t => t.RequiresAttention).HasFilter("requires_attention");
    }
}

internal sealed class StateTransitionConfiguration : IEntityTypeConfiguration<StateTransition>
{
    public void Configure(EntityTypeBuilder<StateTransition> builder)
    {
        builder.ToTable("state_transitions");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Sequence).UseIdentityAlwaysColumn();
        builder.Property(s => s.FromStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.ToStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Reason).HasMaxLength(StateTransition.MaxReasonLength).IsRequired();
        builder.Property(s => s.Source).HasMaxLength(30).IsRequired();
        builder.HasIndex(s => s.Sequence).IsUnique();
        builder.HasIndex(s => new { s.TransactionId, s.Sequence });
    }
}

internal sealed class ProviderAttemptConfiguration : IEntityTypeConfiguration<ProviderAttempt>
{
    public void Configure(EntityTypeBuilder<ProviderAttempt> builder)
    {
        builder.ToTable("provider_attempts");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Provider).HasMaxLength(Transaction.MaxProviderLength).IsRequired();
        builder.Property(a => a.RequestReference).HasMaxLength(ProviderAttempt.MaxReferenceLength).IsRequired();
        builder.Property(a => a.ProviderReference).HasMaxLength(ProviderAttempt.MaxReferenceLength);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.ErrorCode).HasMaxLength(Transaction.MaxCodeLength);
        builder.Property(a => a.ErrorMessage).HasMaxLength(Transaction.MaxFailureMessageLength);
        builder.Ignore(a => a.IsResolved);
        builder.HasIndex(a => a.RequestReference).IsUnique();
        builder.HasIndex(a => new { a.TransactionId, a.Number }).IsUnique();
        builder.HasIndex(a => new { a.Provider, a.ProviderReference });
    }
}

internal sealed class FeeScheduleConfiguration : IEntityTypeConfiguration<FeeSchedule>
{
    public void Configure(EntityTypeBuilder<FeeSchedule> builder)
    {
        builder.ToTable("fee_schedules", t =>
        {
            t.HasCheckConstraint("ck_fee_schedules_basis_points", $"percentage_basis_points BETWEEN 0 AND {FeeRule.MaxBasisPoints}");
            t.HasCheckConstraint("ck_fee_schedules_amounts", "flat_minor_units >= 0 AND (cap_minor_units IS NULL OR cap_minor_units >= 0)");
        });
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(f => f.CurrencyCode).HasMaxLength(10).IsRequired();
        builder.Property(f => f.UpdatedBy).HasMaxLength(100);
        builder.Property<uint>("xmin").IsRowVersion();
        builder.Ignore(f => f.Rule);
        builder.HasIndex(f => new { f.BusinessId, f.Kind, f.CurrencyCode }).IsUnique().HasDatabaseName(TransactionConstraintNames.FeeScheduleUnique);
    }
}

/// <summary>Migration SQL making status history append-only, like the audit log.</summary>
internal static class StateTransitionSql
{
    public const string AppendOnly = """
        CREATE FUNCTION transactions.state_transitions_reject_mutation() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'state_transitions is append-only; % is not permitted', TG_OP USING ERRCODE = 'restrict_violation';
        END;
        $$;

        CREATE TRIGGER trg_state_transitions_immutable
            BEFORE UPDATE OR DELETE ON transactions.state_transitions
            FOR EACH ROW EXECUTE FUNCTION transactions.state_transitions_reject_mutation();

        CREATE TRIGGER trg_state_transitions_no_truncate
            BEFORE TRUNCATE ON transactions.state_transitions
            FOR EACH STATEMENT EXECUTE FUNCTION transactions.state_transitions_reject_mutation();
        """;

    public const string DropAppendOnly = """
        DROP TRIGGER IF EXISTS trg_state_transitions_no_truncate ON transactions.state_transitions;
        DROP TRIGGER IF EXISTS trg_state_transitions_immutable ON transactions.state_transitions;
        DROP FUNCTION IF EXISTS transactions.state_transitions_reject_mutation();
        """;
}
