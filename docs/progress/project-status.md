# Project Status

_Last updated: 2026-12-18_

**Current phase:** Phase 2 — Core Financial Ledger (implemented, awaiting review/acceptance)
**Next phase:** Phase 3 — Identity, Access & Merchant Onboarding (per `feature-roadmap.md`)

## Completed
- Phase 0 architecture package (docs in `/docs`).
- Phase 1 foundation: solution structure, outbox, messaging, observability, security middleware, CI, Docker stack.
- Phase 2 ledger:
  - Accounts with status lifecycle; four-counter balances; immutable journal; holds with partial post, void and expiry;
    reversals; statements; per-currency trial balance; integrity verification.
  - Idempotency (request hashing, concurrent-duplicate replay), deadlock-free locking, overdraft protection.
  - Database guards: append-only journal, no late entries, deferred per-currency balance check, currency foreign key.
  - Worker jobs: hold expiry and integrity monitoring.
  - `Money.MultiplyByRate` and `Money.Allocate`.
- 137 automated tests passing.

## In progress
- Phase 2 acceptance review.

## Blocked
- Phase 6 partner integration: no partner agreement yet.
- Regulatory assumptions RA-01…RA-12 unvalidated.

## Testing status
| Suite | Tests | Status |
|---|---|---|
| Unit (`Rasch.UnitTests`) | 56 | Passing |
| Ledger domain (`Rasch.Ledger.Tests`) | 22 | Passing |
| Architecture | 8 | Passing |
| Integration (real PostgreSQL/Redis/RabbitMQ) | 51 | Passing |
