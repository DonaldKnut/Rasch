using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rasch.Ledger.Domain;

namespace Rasch.Ledger.Persistence;

internal static class LedgerConstraintNames
{
    public const string AccountCodeUnique = "ux_accounts_code";
    public const string IdempotencyKeyUnique = "ux_journal_transactions_idempotency_key";
    public const string ReferenceUnique = "ux_journal_transactions_reference";
    public const string ReversalUnique = "ux_journal_transactions_reverses_transaction_id";
}

internal sealed class LedgerAccountConfiguration : IEntityTypeConfiguration<LedgerAccount>
{
    public void Configure(EntityTypeBuilder<LedgerAccount> builder)
    {
        builder.ToTable("accounts", table =>
        {
            table.HasCheckConstraint("ck_accounts_type", "type IN ('Asset','Liability','Equity','Revenue','Expense')");
            table.HasCheckConstraint("ck_accounts_normal_side", "normal_side IN ('Debit','Credit')");
            table.HasCheckConstraint("ck_accounts_status", "status IN ('Active','Frozen','Closed')");
        });

        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Code).HasMaxLength(LedgerAccount.MaxCodeLength).IsRequired();
        builder.Property(a => a.Name).HasMaxLength(LedgerAccount.MaxNameLength).IsRequired();
        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.NormalSide).HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.CurrencyCode).HasMaxLength(10).IsRequired();
        builder.Property(a => a.OwnerType).HasMaxLength(LedgerAccount.MaxOwnerLength);
        builder.Property(a => a.OwnerId).HasMaxLength(LedgerAccount.MaxOwnerLength);
        builder.Ignore(a => a.Currency);

        builder.HasIndex(a => a.Code).IsUnique().HasDatabaseName(LedgerConstraintNames.AccountCodeUnique);
        builder.HasIndex(a => new { a.OwnerType, a.OwnerId });

        // Lets journal entries reference (account, currency) so the database rejects an entry in the wrong currency.
        builder.HasAlternateKey(a => new { a.Id, a.CurrencyCode }).HasName("ak_accounts_id_currency");
    }
}

internal sealed class AccountBalanceConfiguration : IEntityTypeConfiguration<AccountBalance>
{
    public void Configure(EntityTypeBuilder<AccountBalance> builder)
    {
        builder.ToTable("account_balances", table =>
        {
            table.HasCheckConstraint("ck_account_balances_non_negative_totals",
                "debits_pending >= 0 AND debits_posted >= 0 AND credits_pending >= 0 AND credits_posted >= 0");
        });

        builder.HasKey(b => b.AccountId);
        builder.Property(b => b.AccountId).ValueGeneratedNever();
        builder.Property(b => b.CurrencyCode).HasMaxLength(10).IsRequired();
        builder.Property(b => b.Version).IsConcurrencyToken();

        builder.HasOne<LedgerAccount>()
            .WithOne()
            .HasForeignKey<AccountBalance>(b => new { b.AccountId, b.CurrencyCode })
            .HasPrincipalKey<LedgerAccount>(a => new { a.Id, a.CurrencyCode })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class JournalTransactionConfiguration : IEntityTypeConfiguration<JournalTransaction>
{
    public void Configure(EntityTypeBuilder<JournalTransaction> builder)
    {
        builder.ToTable("journal_transactions", table =>
        {
            table.HasCheckConstraint("ck_journal_transactions_kind", "kind IN ('Posted','Pending','PostPending','Reversal')");
            table.HasCheckConstraint("ck_journal_transactions_post_pending_link",
                "(kind = 'PostPending') = (pending_transaction_id IS NOT NULL)");
            table.HasCheckConstraint("ck_journal_transactions_reversal_link",
                "(kind = 'Reversal') = (reverses_transaction_id IS NOT NULL)");
        });

        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.Reference).HasMaxLength(JournalTransaction.MaxReferenceLength).IsRequired();
        builder.Property(t => t.IdempotencyKey).HasMaxLength(JournalTransaction.MaxIdempotencyKeyLength).IsRequired();
        builder.Property(t => t.RequestHash).HasMaxLength(64).IsFixedLength().IsRequired();
        builder.Property(t => t.Kind).HasConversion<string>().HasMaxLength(20);
        builder.Property(t => t.Type).HasMaxLength(JournalTransaction.MaxTypeLength).IsRequired();
        builder.Property(t => t.Description).HasMaxLength(JournalTransaction.MaxDescriptionLength);
        builder.Property(t => t.Metadata).HasColumnType("jsonb");

        builder.HasIndex(t => t.IdempotencyKey).IsUnique().HasDatabaseName(LedgerConstraintNames.IdempotencyKeyUnique);
        builder.HasIndex(t => t.Reference).IsUnique().HasDatabaseName(LedgerConstraintNames.ReferenceUnique);
        builder.HasIndex(t => t.ReversesTransactionId)
            .IsUnique()
            .HasFilter("reverses_transaction_id IS NOT NULL")
            .HasDatabaseName(LedgerConstraintNames.ReversalUnique);
        builder.HasIndex(t => t.PendingTransactionId)
            .IsUnique()
            .HasFilter("pending_transaction_id IS NOT NULL")
            .HasDatabaseName("ux_journal_transactions_pending_transaction_id");

        builder.HasOne<JournalTransaction>().WithMany().HasForeignKey(t => t.PendingTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalTransaction>().WithMany().HasForeignKey(t => t.ReversesTransactionId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(t => t.Entries)
            .WithOne()
            .HasForeignKey(e => e.TransactionId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(t => t.Entries).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class JournalEntryConfiguration : IEntityTypeConfiguration<JournalEntry>
{
    public void Configure(EntityTypeBuilder<JournalEntry> builder)
    {
        builder.ToTable("journal_entries", table =>
        {
            table.HasCheckConstraint("ck_journal_entries_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_journal_entries_side", "side IN ('Debit','Credit')");
        });

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Sequence).UseIdentityAlwaysColumn();
        builder.Property(e => e.Side).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.CurrencyCode).HasMaxLength(10).IsRequired();

        builder.HasIndex(e => e.Sequence).IsUnique();
        builder.HasIndex(e => new { e.AccountId, e.Sequence });

        builder.HasOne<LedgerAccount>()
            .WithMany()
            .HasForeignKey(e => new { e.AccountId, e.CurrencyCode })
            .HasPrincipalKey(a => new { a.Id, a.CurrencyCode })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PendingTransferConfiguration : IEntityTypeConfiguration<PendingTransfer>
{
    public void Configure(EntityTypeBuilder<PendingTransfer> builder)
    {
        builder.ToTable("pending_transfers", table =>
        {
            table.HasCheckConstraint("ck_pending_transfers_status", "status IN ('Open','Posted','Voided','Expired')");
            table.HasCheckConstraint("ck_pending_transfers_amount_positive", "amount > 0");
            table.HasCheckConstraint("ck_pending_transfers_posted_amount",
                "(status = 'Posted') = (posted_amount IS NOT NULL) AND (posted_amount IS NULL OR (posted_amount > 0 AND posted_amount <= amount))");
            table.HasCheckConstraint("ck_pending_transfers_distinct_accounts", "debit_account_id <> credit_account_id");
        });

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).HasColumnName("transaction_id").ValueGeneratedNever();
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.CurrencyCode).HasMaxLength(10).IsRequired();
        builder.Property(p => p.ResolutionReason).HasMaxLength(PendingTransfer.MaxReasonLength);

        builder.HasIndex(p => p.ExpiresAt)
            .HasFilter("status = 'Open'")
            .HasDatabaseName("ix_pending_transfers_open_expiry");

        builder.HasOne<JournalTransaction>().WithOne().HasForeignKey<PendingTransfer>(p => p.Id).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<JournalTransaction>().WithMany().HasForeignKey(p => p.ResolvedByTransactionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LedgerAccount>().WithMany().HasForeignKey(p => p.DebitAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<LedgerAccount>().WithMany().HasForeignKey(p => p.CreditAccountId).OnDelete(DeleteBehavior.Restrict);
    }
}
