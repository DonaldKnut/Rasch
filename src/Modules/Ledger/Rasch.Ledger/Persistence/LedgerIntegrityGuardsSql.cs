namespace Rasch.Ledger.Persistence;

/// <summary>
/// Database-enforced ledger invariants. These hold even if application code is bypassed (manual SQL, a bug, a new service):
/// <list type="bullet">
/// <item>Journal transactions and entries can never be updated, deleted or truncated.</item>
/// <item>Entries can only be inserted by the database transaction that created their journal transaction,
/// so a committed transaction can never gain entries later.</item>
/// <item>At commit, every journal transaction has at least two entries and debits equal credits per currency.</item>
/// </list>
/// </summary>
internal static class LedgerIntegrityGuardsSql
{
    public const string Up = """
        ALTER TABLE ledger.journal_transactions
            ADD COLUMN created_txid xid8 NOT NULL DEFAULT pg_current_xact_id();

        CREATE FUNCTION ledger.reject_mutation() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            RAISE EXCEPTION 'ledger.% is append-only; % is not permitted', TG_TABLE_NAME, TG_OP
                USING ERRCODE = 'restrict_violation';
        END;
        $$;

        CREATE TRIGGER trg_journal_transactions_immutable
            BEFORE UPDATE OR DELETE ON ledger.journal_transactions
            FOR EACH ROW EXECUTE FUNCTION ledger.reject_mutation();

        CREATE TRIGGER trg_journal_transactions_no_truncate
            BEFORE TRUNCATE ON ledger.journal_transactions
            FOR EACH STATEMENT EXECUTE FUNCTION ledger.reject_mutation();

        CREATE TRIGGER trg_journal_entries_immutable
            BEFORE UPDATE OR DELETE ON ledger.journal_entries
            FOR EACH ROW EXECUTE FUNCTION ledger.reject_mutation();

        CREATE TRIGGER trg_journal_entries_no_truncate
            BEFORE TRUNCATE ON ledger.journal_entries
            FOR EACH STATEMENT EXECUTE FUNCTION ledger.reject_mutation();

        CREATE FUNCTION ledger.guard_entry_append() RETURNS trigger
        LANGUAGE plpgsql AS $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM ledger.journal_transactions t
                WHERE t.id = NEW.transaction_id AND t.created_txid = pg_current_xact_id()) THEN
                RAISE EXCEPTION 'entries can only be added to journal transaction % by the database transaction that created it', NEW.transaction_id
                    USING ERRCODE = 'restrict_violation';
            END IF;
            RETURN NEW;
        END;
        $$;

        CREATE TRIGGER trg_journal_entries_append_guard
            BEFORE INSERT ON ledger.journal_entries
            FOR EACH ROW EXECUTE FUNCTION ledger.guard_entry_append();

        CREATE FUNCTION ledger.assert_transaction_balanced() RETURNS trigger
        LANGUAGE plpgsql AS $$
        DECLARE
            entry_count integer;
            unbalanced_currency text;
        BEGIN
            SELECT count(*) INTO entry_count FROM ledger.journal_entries WHERE transaction_id = NEW.id;
            IF entry_count < 2 THEN
                RAISE EXCEPTION 'journal transaction % has % entries; at least two are required', NEW.id, entry_count
                    USING ERRCODE = 'check_violation';
            END IF;

            SELECT currency_code INTO unbalanced_currency
            FROM ledger.journal_entries
            WHERE transaction_id = NEW.id
            GROUP BY currency_code
            HAVING sum(CASE WHEN side = 'Debit' THEN amount ELSE -amount END) <> 0
            LIMIT 1;

            IF unbalanced_currency IS NOT NULL THEN
                RAISE EXCEPTION 'journal transaction % does not balance in %', NEW.id, unbalanced_currency
                    USING ERRCODE = 'check_violation';
            END IF;

            RETURN NULL;
        END;
        $$;

        CREATE CONSTRAINT TRIGGER trg_journal_transactions_balanced
            AFTER INSERT ON ledger.journal_transactions
            DEFERRABLE INITIALLY DEFERRED
            FOR EACH ROW EXECUTE FUNCTION ledger.assert_transaction_balanced();
        """;

    public const string Down = """
        DROP TRIGGER IF EXISTS trg_journal_transactions_balanced ON ledger.journal_transactions;
        DROP TRIGGER IF EXISTS trg_journal_entries_append_guard ON ledger.journal_entries;
        DROP TRIGGER IF EXISTS trg_journal_entries_no_truncate ON ledger.journal_entries;
        DROP TRIGGER IF EXISTS trg_journal_entries_immutable ON ledger.journal_entries;
        DROP TRIGGER IF EXISTS trg_journal_transactions_no_truncate ON ledger.journal_transactions;
        DROP TRIGGER IF EXISTS trg_journal_transactions_immutable ON ledger.journal_transactions;
        DROP FUNCTION IF EXISTS ledger.assert_transaction_balanced();
        DROP FUNCTION IF EXISTS ledger.guard_entry_append();
        DROP FUNCTION IF EXISTS ledger.reject_mutation();
        ALTER TABLE ledger.journal_transactions DROP COLUMN IF EXISTS created_txid;
        """;
}
