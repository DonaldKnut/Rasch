# Financial Ledger Design

Status: **implemented (Phase 2), awaiting acceptance.** Code: `src/Modules/Ledger`. Public surface:
`Rasch.Ledger.Contracts` (`ILedger`, `ILedgerReporting`, requests, DTOs, events, error codes).

## Principles

- Double-entry: every journal transaction balances **per currency** (Σ debits = Σ credits).
- Posted entries are immutable. Corrections are reversal transactions, never updates.
- Integer minor units (`bigint`) for amounts. `Money.MultiplyByRate` (explicit rounding mode) and
  `Money.Allocate` (largest remainder, never loses a minor unit) are the only ways to derive amounts.
- The ledger is the authoritative record of obligations; it is not proof of external settlement.
- Inspired by TigerBeetle's account/transfer model, implemented on PostgreSQL (ADR-005).
- Guarantees are enforced twice: in application code and again by the database.

## Accounts (`ledger.accounts`)

| Field | Notes |
|---|---|
| `id` | UUIDv7 |
| `code` | Unique lower-case path, e.g. `liability:merchant:{id}:ngn:available` (`LedgerAccountCodes`) |
| `owner_type`, `owner_id` | Opaque to the ledger |
| `currency_code` | Immutable; part of alternate key `(id, currency_code)` |
| `type` / `normal_side` | asset, liability, equity, revenue, expense; normal side derived from type |
| `allow_negative_balance` | false by default; enforced under lock |
| `status` | Active, Frozen, Closed |

Balance categories (pending, available, reserve, payable, settlement) are **separate accounts**, so moving funds
between them is an ordinary balanced transfer.

Status rules: Frozen accounts reject new transfers and holds but accept **reversals** (so erroneous or fraudulent
credits can be removed). Closing requires zero posted balance and no open holds; Closed accounts reject everything.

## Balances (`ledger.account_balances`)

Four monotonic counters per account: `debits_pending`, `debits_posted`, `credits_pending`, `credits_posted`
(CHECK ≥ 0), plus `version` (optimistic concurrency token, incremented on every change).

- Posted (credit-normal) = `credits_posted − debits_posted`
- Available (credit-normal) = `credits_posted − debits_posted − debits_pending` (incoming holds are not spendable)
- Debit-normal accounts mirror this.
- Updated in the same database transaction as the entries, under `SELECT … FOR UPDATE` taken in ascending
  account-id order in a single statement. Lock order across all commands: pending-transfer row first, then balances.
- Overdraft rule: an account without `allow_negative_balance` may not end below zero **if the operation reduced its
  available balance**. Accounts already negative may still receive funds.
- Never computed by summing entries in an API path. The integrity job recomputes from entries and alerts on drift.

## Journal (`ledger.journal_transactions`, `ledger.journal_entries`)

Transaction kinds: `Posted`, `Pending` (creates a hold), `PostPending` (posts a hold), `Reversal`.

- `idempotency_key` UNIQUE, `reference` UNIQUE, `request_hash` (SHA-256 of a length-prefixed canonical form).
- Entries reference `(account_id, currency_code)` → `accounts(id, currency_code)`: the database rejects an entry
  whose currency differs from its account.
- `sequence` is an identity column (always generated) used for statement cursors.
- Partial unique indexes: one reversal per transaction; one posting per hold.

### Database guards (`LedgerIntegrityGuardsSql`, applied by migration `LedgerCore`)

| Guard | Mechanism |
|---|---|
| No UPDATE/DELETE of transactions or entries | `BEFORE UPDATE OR DELETE` row triggers → `restrict_violation` |
| No TRUNCATE | `BEFORE TRUNCATE` statement triggers |
| No entries appended to a committed transaction | `created_txid xid8 DEFAULT pg_current_xact_id()` on the transaction; `BEFORE INSERT` on entries requires it to equal the inserting transaction's top-level xid |
| Every transaction balances, ≥ 2 entries | `DEFERRABLE INITIALLY DEFERRED` constraint trigger evaluated at COMMIT, per currency |

These hold for any client, including manual SQL. Production must additionally run the application under a role
without `TRUNCATE`/`DDL` privileges (see OI-10), since a superuser can disable triggers.

## Command execution

Every money-moving command follows one path (`LedgerService.ExecuteIdempotentAsync`):

1. Stateless validation (`TransferRules`), before any database work.
2. Look up the idempotency key: same hash → return the original result with `WasReplayed = true`;
   different hash → `ledger.idempotency_key_reused`.
3. Begin transaction; lock; validate against locked state; apply balance changes; append journal.
4. Commit. A unique violation on the idempotency key (concurrent duplicate) rolls back and replays the winner;
   on the reference → `ledger.duplicate_reference`; on the reversal index → `ledger.already_reversed`.
5. Any failure rolls back completely: no partial entries, no balance changes. A failed attempt does not consume
   the idempotency key, so a corrected retry with the same key succeeds.

Domain events (`LedgerAccountOpened`, `LedgerAccountStatusChanged`, `LedgerTransactionRecorded`,
`PendingTransferResolved`) are written to `ledger.outbox_messages` in the same transaction.

## Two-phase transfers (holds)

- `CreatePendingTransfer`: two legs, distinct accounts, positive amount, future expiry. Increments pending counters;
  checks the debit account's available balance.
- `PostPendingTransfer`: full or partial amount (≤ held). Releases the whole hold and posts the chosen amount in one
  transaction; the remainder returns to available. Exactly once (`pending_already_resolved` afterwards).
- `VoidPendingTransfer`: releases the hold; repeating a void succeeds idempotently. Creates no journal transaction.
- Expiry: `PendingTransferExpiryService` (worker, default every 30 s) releases due holds with `FOR UPDATE SKIP LOCKED`.
  A post attempted after expiry releases the hold and returns `ledger.pending_expired` instead of posting.

## Reversals

Allowed for `Posted` and `PostPending` transactions only, once. Mirrors every entry onto the opposite side and links
`reverses_transaction_id`. The already-reversed check runs after the balance locks are held, so concurrent reversals
cannot double-reverse. Reversals are subject to the overdraft rule: if the funds have already moved on, the reversal is
refused and must be handled as a separate business process.

## Reporting and integrity

- `GetStatementAsync`: entries for an account in sequence order, cursor-paged (max 500).
- `GetTrialBalanceAsync(currency)`: posted debits/credits per account; `IsBalanced` must always be true.
- `VerifyIntegrityAsync`: recomputes all four counters for every account from the journal and lists unbalanced
  transactions. `LedgerIntegrityMonitorService` (worker, default hourly) logs **Critical** on any finding.

## Example: ₦10,000 collection with ₦100 fee

1. Partner webhook (credit reported):
   - Dr `asset:partner:x:receivable` 1,000,000 kobo
   - Cr `liability:merchant:m:ngn:pending` 990,000
   - Cr `revenue:fees:collection:ngn` 10,000
2. Partner settlement reconciled:
   - Dr `asset:bank:x:settlement` 1,000,000 / Cr `asset:partner:x:receivable` 1,000,000
   - Dr `liability:merchant:m:ngn:pending` 990,000 / Cr `liability:merchant:m:ngn:available` 990,000

## Deferred

- Hot-account sharding (TD-06).
- Maker-checker manual adjustments (Phase 8 back office): an approved adjustment posts a normal transaction.
- Participation of other modules' writes in the same database transaction (TD-07).
- Hash chain over entries for tamper evidence beyond triggers (TD-08).

## Phase 2 acceptance tests

See `docs/progress/phase-completion.md` for the test-to-criterion mapping.
