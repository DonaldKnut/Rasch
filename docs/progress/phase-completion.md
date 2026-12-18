# Phase Completion

A phase is complete only when implemented, tested, documented and its acceptance criteria are verified.

## Phase 0 — Product Discovery & Architecture
Status: **Delivered (documentation)**. Regulatory assumptions remain unvalidated by counsel.

## Phase 1 — Project Foundation
Status: **Implemented — awaiting acceptance**

| Acceptance criterion | Evidence | Result |
|---|---|---|
| Solution builds with zero warnings (warnings are errors) | `dotnet build Rasch.slnx` | Pass |
| `docker compose up` brings the stack to healthy | `/health/ready` via Nginx on :8088 | Pass (verified locally 2026-12-18) |
| Architecture test fails when a module references another module's internals | `Rule_RejectsModuleReferencingAnotherModulesInternals` | Pass |
| Real assemblies respect boundaries | `ProductionAssemblies_RespectModuleBoundaries` | Pass |
| No floating-point money anywhere in production code | `ProductionCode_DeclaresNoFloatingPointFieldsPropertiesOrSignatures` | Pass |
| Currency mismatches rejected | `MoneyTests.Add_DifferentCurrencies_IsRejected`, `Compare_…` | Pass |
| Logs contain no secrets | `SensitiveDataEnricherTests` | Pass |
| Health checks report PostgreSQL, Redis, RabbitMQ | `Ready_ReportsPostgresRedisAndRabbitMqAsHealthy` | Pass |
| Migrations applied into module schema | `Startup_AppliesAllLedgerMigrationsIntoTheLedgerSchema` | Pass |
| Outbox publishes with broker confirmation; failure backs off | `OutboxProcessorTests` | Pass |
| Domain events stored atomically with state | `DomainEventsToOutboxInterceptorTests` | Pass |
| CI pipeline defined | `.github/workflows/ci.yml` | Defined — first run pending on GitHub |

## Phase 2 — Core Financial Ledger
Status: Not started. Entry criteria: Phase 1 accepted.
