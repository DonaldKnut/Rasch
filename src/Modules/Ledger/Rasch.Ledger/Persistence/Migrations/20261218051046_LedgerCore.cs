using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Rasch.Ledger.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LedgerCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "accounts",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    code = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    normal_side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    owner_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    owner_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    allow_negative_balance = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_accounts", x => x.id);
                    table.UniqueConstraint("ak_accounts_id_currency", x => new { x.id, x.currency_code });
                    table.CheckConstraint("ck_accounts_normal_side", "normal_side IN ('Debit','Credit')");
                    table.CheckConstraint("ck_accounts_status", "status IN ('Active','Frozen','Closed')");
                    table.CheckConstraint("ck_accounts_type", "type IN ('Asset','Liability','Equity','Revenue','Expense')");
                });

            migrationBuilder.CreateTable(
                name: "journal_transactions",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    request_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    metadata = table.Column<string>(type: "jsonb", nullable: true),
                    pending_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    reverses_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_transactions", x => x.id);
                    table.CheckConstraint("ck_journal_transactions_kind", "kind IN ('Posted','Pending','PostPending','Reversal')");
                    table.CheckConstraint("ck_journal_transactions_post_pending_link", "(kind = 'PostPending') = (pending_transaction_id IS NOT NULL)");
                    table.CheckConstraint("ck_journal_transactions_reversal_link", "(kind = 'Reversal') = (reverses_transaction_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_journal_transactions_journal_transactions_pending_transacti",
                        column: x => x.pending_transaction_id,
                        principalSchema: "ledger",
                        principalTable: "journal_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_journal_transactions_journal_transactions_reverses_transact",
                        column: x => x.reverses_transaction_id,
                        principalSchema: "ledger",
                        principalTable: "journal_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "account_balances",
                schema: "ledger",
                columns: table => new
                {
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    debits_pending = table.Column<long>(type: "bigint", nullable: false),
                    debits_posted = table.Column<long>(type: "bigint", nullable: false),
                    credits_pending = table.Column<long>(type: "bigint", nullable: false),
                    credits_posted = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account_balances", x => x.account_id);
                    table.CheckConstraint("ck_account_balances_non_negative_totals", "debits_pending >= 0 AND debits_posted >= 0 AND credits_pending >= 0 AND credits_posted >= 0");
                    table.ForeignKey(
                        name: "fk_account_balances_accounts_account_id_currency_code",
                        columns: x => new { x.account_id, x.currency_code },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "id", "currency_code" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "journal_entries",
                schema: "ledger",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    side = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_entries", x => x.id);
                    table.CheckConstraint("ck_journal_entries_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_journal_entries_side", "side IN ('Debit','Credit')");
                    table.ForeignKey(
                        name: "fk_journal_entries_accounts_account_id_currency_code",
                        columns: x => new { x.account_id, x.currency_code },
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumns: new[] { "id", "currency_code" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_journal_entries_journal_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalSchema: "ledger",
                        principalTable: "journal_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "pending_transfers",
                schema: "ledger",
                columns: table => new
                {
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debit_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credit_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<long>(type: "bigint", nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    posted_amount = table.Column<long>(type: "bigint", nullable: true),
                    resolved_by_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    resolution_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    resolved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pending_transfers", x => x.transaction_id);
                    table.CheckConstraint("ck_pending_transfers_amount_positive", "amount > 0");
                    table.CheckConstraint("ck_pending_transfers_distinct_accounts", "debit_account_id <> credit_account_id");
                    table.CheckConstraint("ck_pending_transfers_posted_amount", "(status = 'Posted') = (posted_amount IS NOT NULL) AND (posted_amount IS NULL OR (posted_amount > 0 AND posted_amount <= amount))");
                    table.CheckConstraint("ck_pending_transfers_status", "status IN ('Open','Posted','Voided','Expired')");
                    table.ForeignKey(
                        name: "fk_pending_transfers_accounts_credit_account_id",
                        column: x => x.credit_account_id,
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pending_transfers_accounts_debit_account_id",
                        column: x => x.debit_account_id,
                        principalSchema: "ledger",
                        principalTable: "accounts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pending_transfers_journal_transactions_resolved_by_transact",
                        column: x => x.resolved_by_transaction_id,
                        principalSchema: "ledger",
                        principalTable: "journal_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pending_transfers_journal_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalSchema: "ledger",
                        principalTable: "journal_transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_account_balances_account_id_currency_code",
                schema: "ledger",
                table: "account_balances",
                columns: new[] { "account_id", "currency_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_accounts_owner_type_owner_id",
                schema: "ledger",
                table: "accounts",
                columns: new[] { "owner_type", "owner_id" });

            migrationBuilder.CreateIndex(
                name: "ux_accounts_code",
                schema: "ledger",
                table: "accounts",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_account_id_currency_code",
                schema: "ledger",
                table: "journal_entries",
                columns: new[] { "account_id", "currency_code" });

            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_account_id_sequence",
                schema: "ledger",
                table: "journal_entries",
                columns: new[] { "account_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_sequence",
                schema: "ledger",
                table: "journal_entries",
                column: "sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_journal_entries_transaction_id",
                schema: "ledger",
                table: "journal_entries",
                column: "transaction_id");

            migrationBuilder.CreateIndex(
                name: "ux_journal_transactions_idempotency_key",
                schema: "ledger",
                table: "journal_transactions",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_journal_transactions_pending_transaction_id",
                schema: "ledger",
                table: "journal_transactions",
                column: "pending_transaction_id",
                unique: true,
                filter: "pending_transaction_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_journal_transactions_reference",
                schema: "ledger",
                table: "journal_transactions",
                column: "reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_journal_transactions_reverses_transaction_id",
                schema: "ledger",
                table: "journal_transactions",
                column: "reverses_transaction_id",
                unique: true,
                filter: "reverses_transaction_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_pending_transfers_credit_account_id",
                schema: "ledger",
                table: "pending_transfers",
                column: "credit_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_pending_transfers_debit_account_id",
                schema: "ledger",
                table: "pending_transfers",
                column: "debit_account_id");

            migrationBuilder.CreateIndex(
                name: "ix_pending_transfers_open_expiry",
                schema: "ledger",
                table: "pending_transfers",
                column: "expires_at",
                filter: "status = 'Open'");

            migrationBuilder.CreateIndex(
                name: "ix_pending_transfers_resolved_by_transaction_id",
                schema: "ledger",
                table: "pending_transfers",
                column: "resolved_by_transaction_id");

            migrationBuilder.Sql(LedgerIntegrityGuardsSql.Up);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(LedgerIntegrityGuardsSql.Down);

            migrationBuilder.DropTable(
                name: "account_balances",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "journal_entries",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "pending_transfers",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "accounts",
                schema: "ledger");

            migrationBuilder.DropTable(
                name: "journal_transactions",
                schema: "ledger");
        }
    }
}
