# Financial Ledger Design

Status: **design approved for Phase 2 implementation.** Nothing below is implemented yet except the `ledger` schema,
its outbox, and the `Money`/`Currency` primitives.

## Principles

- Double-entry: every journal transaction balances **per currency** (Σ debits = Σ credits).
- Posted entries are immutable. Corrections are reversal or adjustment transactions, never updates.
- Integer minor units (`bigint`) for amounts; `numeric` only for FX rates and fee percentages.
- The ledger is the authoritative record of obligations; it is not proof of external settlement.
- Inspired by TigerBeetle's account/transfer model, implemented on PostgreSQL (ADR-005).

## Accounts

| Field | Notes |
|---|---|
| `id` | UUIDv7 |
| `code` | Human-readable unique path, e.g. `liability:merchant:{id}:NGN:available` |
| `owner_type`, `owner_id` | Opaque to the ledger |
| `currency` | Immutable |
| `type` | asset, liability, equity, revenue, expense |
| `normal_side` | debit or credit |
| `allow_negative` | false by default; enforced under lock |
| `status` | active, frozen, closed |

Balance categories (pending, available, reserve, payable, settlement) are **separate accounts**, so moving funds
between them is an ordinary balanced transfer and every balance remains double-entry.

## Balances

`account_balances(account_id, debits_pending, debits_posted, credits_pending, credits_posted, version, last_entry_id)`

- Available (credit-normal) = `credits_posted − debits_posted − debits_pending`
- Updated in the same transaction as the entries, under `SELECT … FOR UPDATE` taken in ascending account-id order
  (deadlock avoidance).
- Never computed by summing entries in an API path. A nightly integrity job recomputes from entries and alerts on drift.

## Two-phase transfers (holds)

`CreatePendingTransfer` increments `*_pending`; `PostPending` (full or partial) moves to `*_posted`; `VoidPending`
releases. Pending transfers carry an expiry; expiry voids automatically through the worker.

## Journal transactions

`journal_transactions(id, reference UNIQUE, idempotency_key UNIQUE, request_hash, type, effective_date, reverses_id, metadata)`
`journal_entries(id, transaction_id, account_id, side, amount CHECK > 0, currency)`

- Same idempotency key + same request hash → return the original result.
- Same key + different hash → reject (`422 idempotency_key_reused`).
- A deferred constraint trigger verifies balance per currency at commit.
- Triggers reject `UPDATE`/`DELETE` on entries; the application role is not granted them.
- Optional hash chain over entries for tamper evidence (Phase 2 decision).

## Hot accounts

Platform revenue and partner settlement accounts are touched by most transactions. They are split into N sub-accounts
chosen by hash, with a scheduled sweep to the parent. Designed in from Phase 2.

## Manual adjustments

Maker-checker: an `AdjustmentRequest` is proposed by one operator and approved by a different operator with the
required permission; approval posts a normal journal transaction referencing the request. No direct balance edits.

## Example: ₦10,000 collection with ₦100 fee

1. Partner webhook (credit reported):
   - Dr `asset:partner:X:receivable` 1,000,000 kobo
   - Cr `liability:merchant:M:NGN:pending` 990,000
   - Cr `revenue:fees:collection:NGN` 10,000
2. Partner settlement reconciled:
   - Dr `asset:bank:X:settlement` 1,000,000 / Cr `asset:partner:X:receivable` 1,000,000
   - Dr `liability:merchant:M:NGN:pending` 990,000 / Cr `liability:merchant:M:NGN:available` 990,000

## Phase 2 acceptance tests (must pass before Phase 3+)

- Every posted journal balances per currency (property-based).
- Duplicate requests do not duplicate financial effects.
- Concurrent transfers cannot overdraw or corrupt balances (parallel tests on real PostgreSQL).
- Failures leave no partial entries.
- Posted entries cannot be modified, by application or by direct SQL as the application role.
- Currency mismatches are rejected.
