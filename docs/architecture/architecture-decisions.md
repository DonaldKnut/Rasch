# Architecture Decision Records

Format: context → decision → consequences. Status is Accepted unless stated.

## ADR-001 Modular monolith first
**Context:** Early team, unproven load, strong consistency needs between transactions and ledger.
**Decision:** One API host and one worker host built from bounded modules with schema-per-module.
**Consequences:** Simple deployment and local transactions; boundaries enforced by architecture tests so modules can be extracted later.

## ADR-002 PostgreSQL is the only source of financial truth
**Decision:** All authoritative state lives in PostgreSQL. Redis and RabbitMQ never hold authoritative financial state.
**Consequences:** Cache loss or broker loss cannot lose money; recovery always starts from PostgreSQL.

## ADR-003 Integer minor units for money
**Decision:** `Money` = `long` minor units + registered `Currency`. `decimal` only for rates/percentages. No `float`/`double`/`Half` in production signatures (architecture test).
**Consequences:** Exact arithmetic; ±9.2×10¹⁸ minor units range (≈ ₦92 quadrillion) is sufficient.

## ADR-004 Own transactional outbox/inbox instead of MassTransit
**Context:** MassTransit v9 requires a commercial licence and v8 open-source support ends around the end of 2026. The outbox is on the critical path of financial correctness.
**Decision:** Small in-house outbox (EF interceptor + `FOR UPDATE SKIP LOCKED` dispatcher) over `RabbitMQ.Client` 7 with publisher confirms and an alternate exchange for unrouted messages.
**Consequences:** Full control and no licence exposure; we own retry, dead-lettering and inbox de-duplication code.

## ADR-005 Ledger modelled on accounts + two-phase transfers
**Decision:** Balance categories are separate accounts; holds are pending transfers with posted/pending debit/credit totals per account.
**Consequences:** Every balance stays double-entry; holds are auditable; model maps cleanly to a dedicated ledger engine if ever needed.

## ADR-006 Synchronous in-process ledger calls, two-phase contract
**Decision:** While sharing a database, modules post to the ledger in the same DB transaction. The Contracts API is reserve → commit/void.
**Consequences:** Atomicity now; extraction later becomes a protocol change, not a redesign.

## ADR-007 No MediatR
**Context:** MediatR v13+ is commercially licensed; its value here is small.
**Decision:** Plain application services/handlers resolved by DI. Revisit only if pipeline behaviours become genuinely needed.

## ADR-008 Sandbox and production are separate deployments
**Decision:** Different databases, secrets, keys and infrastructure. API keys are environment-bound (`rk_test_…`, `rk_live_…`); each host rejects the other environment's prefix.
**Consequences:** A test key cannot move real money by construction.

## ADR-009 Testing stack
**Decision:** xUnit v3 on Microsoft Testing Platform, Shouldly (FluentAssertions v8 is commercial), Testcontainers for real PostgreSQL/Redis/RabbitMQ, reflection-based architecture tests (no extra library).

## ADR-010 Observability through OpenTelemetry
**Decision:** Traces, metrics and logs exported via OTLP; Serilog for structured logs with a redaction enricher; Grafana LGTM locally.
**Consequences:** Vendor-neutral; production backend can change without code changes.

## ADR-011 No connection-level retries on financial DbContexts
**Decision:** Npgsql/EF retry-on-failure is not enabled. Financial operations use explicit transactions and idempotency; retries are explicit and operation-aware.

## ADR-012 Track .NET 10 LTS package line
**Decision:** Pin Microsoft/EF packages to 10.0.x (not 11.x) via central package management with transitive pinning.

## ADR-013 Opaque bearer tokens with server-side sessions, not JWTs
**Context:** Merchant dashboards and server integrations both need credentials; financial platforms need instant revocation.
**Decision:** One `Rasch` authentication scheme over prefixed opaque tokens (`rss_` sessions, `rk_test_`/`rk_live_` API keys). Only SHA-256 hashes are stored; every request checks the session or key in PostgreSQL. ASP.NET Core Identity's user store and cookie stack are not used; its `PasswordHasher` is.
**Consequences:** Logout, lockout, password change and key revocation take effect on the next request. One database lookup per request (TD-11). No signing keys to rotate.

## ADR-014 Mandatory MFA with token re-issue on elevation
**Decision:** Password sign-in yields a short-lived pending session usable only for MFA. TOTP enrolment is required on first sign-in. Completing MFA revokes the pending session and issues a new token.
**Consequences:** There is no path to business data without a second factor; a token phished before MFA is useless after it.

## ADR-015 Permission-based authorisation with contracts-owned catalog
**Decision:** Permission strings and role→permission maps live in `Rasch.Identity.Contracts`. Endpoints declare required permissions; handlers resolve business permissions from Merchants memberships (`IBusinessDirectory`) and platform permissions from the session's staff role. API key scopes are a subset of grantable permissions and of the creator's own.
**Consequences:** Roles can change without touching endpoints; modules authorise without referencing each other's internals.

## ADR-016 KYB decisions are human; providers supply evidence
**Decision:** `IKybVerificationProvider` results are stored as checks on the case. Only a `platform.kyb.review` holder who is not a member of the business can decide; overriding failed checks requires a note. Approval opens the business's ledger accounts (idempotently) before activation.
**Consequences:** No automated approval path; provider swaps do not change the workflow; an interrupted approval can be retried safely.

## ADR-017 Provider ambiguity is Unknown, never Failed
**Context:** A timeout or transport error after submitting a payout may mean the money has already moved.
**Decision:** Provider attempts are persisted as `Pending` before the call. Timeouts, exceptions and ambiguous
responses map to `Unknown`. Recovery uses inquiry only; an attempt is never resubmitted. Only a definitive
provider failure releases reserved funds. After repeated unsuccessful inquiries the transaction is flagged for
operators while funds stay held.
**Consequences:** Merchants may see delayed payouts instead of false failures; ops tooling (attention queue) is
required before production volume.

## ADR-018 Transaction fees are priced once at creation
**Decision:** Platform defaults live in configuration; businesses may have audited overrides. The fee is computed
when the transaction is created and stored on the row; later price changes never alter existing transactions.
**Consequences:** Statements stay reproducible; pricing experiments cannot rewrite history.
