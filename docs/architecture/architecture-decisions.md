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
**Decision:** Different databases, secrets, keys and infrastructure. API keys are environment-bound (`sk_test_…`, `sk_live_…`).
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
