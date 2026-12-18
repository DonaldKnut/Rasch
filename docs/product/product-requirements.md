# Product Requirements Document

## Vision

Nigerian-headquartered financial infrastructure: one API and one ledger that let businesses and developers collect,
hold, move, convert and reconcile money, backed by progressively owned bank and payment-rail connectivity across Africa.

## Initial product (MVP wedge)

**NGN business collections and payouts on our own ledger.**

- Collections by bank transfer into virtual accounts issued through a licensed partner bank/processor.
- Payouts via the partner's NIP access.
- Merchant balances, fees, settlement and reconciliation on the Rasch ledger.
- Merchant dashboard and developer portal with sandbox.

Rationale: exercises every hard part (ledger, state machine, unknown outcomes, webhooks, reconciliation) while
avoiding early PCI DSS card scope, FX licensing and digital-asset regulation.

## Target customers (sequence)

1. Nigerian SMEs and online businesses.
2. Platforms and marketplaces needing split payments and payouts.
3. Enterprises needing treasury visibility and reconciliation.
4. Financial institutions consuming infrastructure services.

## MVP functional requirements

| ID | Requirement |
|---|---|
| FR-1 | Merchants register, complete KYB through an approved provider, invite team members with roles |
| FR-2 | Merchants create test and live API keys (live only after verification) |
| FR-3 | Create, retrieve and verify payments; every mutating call requires an idempotency key |
| FR-4 | Receive signed webhooks with retries and manual replay |
| FR-5 | View balances (pending, available, reserve) per currency |
| FR-6 | Initiate payouts to verified bank accounts, subject to limits and risk rules |
| FR-7 | Refunds where the channel supports them |
| FR-8 | Settlement reports and transaction exports |
| FR-9 | Operations staff see transactions, exceptions, provider health; sensitive actions require maker-checker |

## Non-functional requirements

| ID | Requirement |
|---|---|
| NFR-1 | Financial correctness over throughput; ledger invariants tested continuously |
| NFR-2 | API p99 < 500 ms excluding provider latency (initial target, to validate) |
| NFR-3 | No data loss on single-node failure: PITR backups, replication (RPO ≤ 5 min, RTO ≤ 1 h initial targets) |
| NFR-4 | Full audit trail for financial and security events |
| NFR-5 | Sandbox and production fully isolated |
| NFR-6 | Published APIs evolve backward-compatibly |

## Out of scope for MVP

Card acquiring, FX, cross-border, stablecoins, ATMs, consumer wallets, lending.
