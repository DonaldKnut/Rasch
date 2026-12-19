using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Rasch.Infrastructure.Audit;

#nullable disable

namespace Rasch.Transactions.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TransactionsCore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "transactions");

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actor_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    target_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    target_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    user_agent = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    correlation_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    details = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_log", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "fee_schedules",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    percentage_basis_points = table.Column<int>(type: "integer", nullable: false),
                    flat_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    cap_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fee_schedules", x => x.id);
                    table.CheckConstraint("ck_fee_schedules_amounts", "flat_minor_units >= 0 AND (cap_minor_units IS NULL OR cap_minor_units >= 0)");
                    table.CheckConstraint("ck_fee_schedules_basis_points", "percentage_basis_points BETWEEN 0 AND 10000");
                });

            migrationBuilder.CreateTable(
                name: "outbox_messages",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox_messages", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "transactions",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    amount_minor = table.Column<long>(type: "bigint", nullable: false),
                    fee_minor = table.Column<long>(type: "bigint", nullable: false),
                    currency_code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    reference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    idempotency_key = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    request_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: true),
                    destination_bank_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    destination_account_number = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    destination_account_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    narration = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    external_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    hold_ledger_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ledger_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    settlement_ledger_transaction_id = table.Column<Guid>(type: "uuid", nullable: true),
                    next_action_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    requires_attention = table.Column<bool>(type: "boolean", nullable: false),
                    attention_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    failure_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    failure_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_transactions", x => x.id);
                    table.CheckConstraint("ck_transactions_amount_positive", "amount_minor > 0");
                    table.CheckConstraint("ck_transactions_collection_fields", "kind <> 'Collection' OR (external_reference IS NOT NULL AND fee_minor <= amount_minor)");
                    table.CheckConstraint("ck_transactions_fee_non_negative", "fee_minor >= 0");
                    table.CheckConstraint("ck_transactions_payout_fields", "kind <> 'Payout' OR (idempotency_key IS NOT NULL AND request_hash IS NOT NULL AND destination_bank_code IS NOT NULL AND destination_account_number IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "provider_attempts",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    request_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    provider_reference = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    error_message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    inquiry_count = table.Column<int>(type: "integer", nullable: false),
                    last_inquiry_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_attempts", x => x.id);
                    table.ForeignKey(
                        name: "fk_provider_attempts_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalSchema: "transactions",
                        principalTable: "transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "state_transitions",
                schema: "transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    transaction_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    to_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    reason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    source = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_state_transitions", x => x.id);
                    table.ForeignKey(
                        name: "fk_state_transitions_transactions_transaction_id",
                        column: x => x.transaction_id,
                        principalSchema: "transactions",
                        principalTable: "transactions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_actor_type_actor_id",
                schema: "transactions",
                table: "audit_log",
                columns: new[] { "actor_type", "actor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_occurred_at",
                schema: "transactions",
                table: "audit_log",
                column: "occurred_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_log_target_type_target_id",
                schema: "transactions",
                table: "audit_log",
                columns: new[] { "target_type", "target_id" });

            migrationBuilder.CreateIndex(
                name: "ux_fee_schedules_business_id_kind_currency_code",
                schema: "transactions",
                table: "fee_schedules",
                columns: new[] { "business_id", "kind", "currency_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_messages_unprocessed",
                schema: "transactions",
                table: "outbox_messages",
                column: "occurred_at",
                filter: "processed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_provider_attempts_provider_provider_reference",
                schema: "transactions",
                table: "provider_attempts",
                columns: new[] { "provider", "provider_reference" });

            migrationBuilder.CreateIndex(
                name: "ix_provider_attempts_request_reference",
                schema: "transactions",
                table: "provider_attempts",
                column: "request_reference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_provider_attempts_transaction_id_number",
                schema: "transactions",
                table: "provider_attempts",
                columns: new[] { "transaction_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_sequence",
                schema: "transactions",
                table: "state_transitions",
                column: "sequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_state_transitions_transaction_id_sequence",
                schema: "transactions",
                table: "state_transitions",
                columns: new[] { "transaction_id", "sequence" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_business_id_created_at",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "business_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_transactions_next_action_at",
                schema: "transactions",
                table: "transactions",
                column: "next_action_at",
                filter: "next_action_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_transactions_requires_attention",
                schema: "transactions",
                table: "transactions",
                column: "requires_attention",
                filter: "requires_attention");

            migrationBuilder.CreateIndex(
                name: "ux_transactions_business_id_idempotency_key",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "business_id", "idempotency_key" },
                unique: true,
                filter: "idempotency_key IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_transactions_business_id_reference",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "business_id", "reference" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_transactions_provider_external_reference",
                schema: "transactions",
                table: "transactions",
                columns: new[] { "provider", "external_reference" },
                unique: true,
                filter: "external_reference IS NOT NULL");

            migrationBuilder.Sql(AuditLogSql.AppendOnly(TransactionsDbContext.SchemaName));
            migrationBuilder.Sql(StateTransitionSql.AppendOnly);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(StateTransitionSql.DropAppendOnly);
            migrationBuilder.Sql(AuditLogSql.DropAppendOnly(TransactionsDbContext.SchemaName));

            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "fee_schedules",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "outbox_messages",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "provider_attempts",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "state_transitions",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "transactions",
                schema: "transactions");
        }
    }
}
