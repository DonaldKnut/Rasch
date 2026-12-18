# Project Status

_Last updated: 2026-12-18_

**Current phase:** Phase 3 — Identity & Merchants (implemented, awaiting review/acceptance)
**Next phase:** Phase 4 — Transaction processing (per `feature-roadmap.md`)

## Completed
- Phase 0 architecture package (docs in `/docs`).
- Phase 1 foundation: solution structure, outbox, messaging, observability, security middleware, CI, Docker stack.
- Phase 2 ledger (awaiting acceptance): accounts, four-counter balances, immutable journal, holds, reversals,
  statements, trial balance, integrity verification, idempotency, database guards, worker jobs.
- Phase 3 identity and merchants (awaiting acceptance):
  - Registration with email verification; enumeration-safe registration, login and password reset.
  - Mandatory TOTP MFA (RFC 6238) with replay protection and one-time recovery codes; pending sessions can only
    complete MFA; MFA completion issues a new token.
  - Account lockout (password and MFA failures), idle and absolute session expiry, logout, password change
    (revokes other sessions) and reset (revokes all sessions).
  - Permission-based RBAC: five merchant roles, two platform staff roles; API keys limited to their business,
    their scopes and their creator's own permissions.
  - Environment-bound API keys (`rk_test_` sandbox, `rk_live_` production), stored as SHA-256 hashes, shown once,
    capped per business; live keys require a verified business.
  - Businesses (NG/GH/KE), team invitations bound to the invited email, last-owner protection under concurrency,
    owner-only control of the owner role.
  - KYB case workflow with a provider abstraction (sandbox provider only), human decision by compliance staff,
    separation of duties, justification required to override failed checks; approval opens the business's ledger
    accounts idempotently and activates it.
  - Append-only audit log in every module schema (database-enforced).
- 229 automated tests passing.

## In progress
- Phase 2 and Phase 3 acceptance review.

## Blocked
- Phase 6 partner integration: no partner agreement yet.
- Production KYB: no licensed registry / tax-ID data provider contracted (sandbox provider only).
- Production email: no transactional email provider configured (development writes `.eml` files).
- Regulatory assumptions RA-01…RA-12 unvalidated.

## Testing status
| Suite | Tests | Status |
|---|---|---|
| Unit (`Rasch.UnitTests`) | 105 | Passing |
| Ledger domain (`Rasch.Ledger.Tests`) | 22 | Passing |
| Architecture | 8 | Passing |
| Integration (real PostgreSQL/Redis/RabbitMQ) | 94 | Passing |
