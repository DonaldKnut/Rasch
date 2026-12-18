# Testing Strategy

Financial correctness takes precedence over throughput.

| Layer | Project | Scope | Runs |
|---|---|---|---|
| Unit | `Rasch.UnitTests` | Pure logic: Money (incl. rate and allocation), Currency, Result, redaction | Every build |
| Ledger domain | `Rasch.Ledger.Tests` | Transfer validation, balance arithmetic, account rules | Every build |
| Architecture | `Rasch.ArchitectureTests` | Module boundaries, infrastructure-free kernel/contracts, no floating-point money | Every build |
| Integration | `Rasch.IntegrationTests` | Real PostgreSQL 17, Redis 7, RabbitMQ 4 via Testcontainers; API pipeline; migrations; outbox; ledger | Every build (Docker required) |
| Ledger invariants | `Rasch.IntegrationTests/Ledger` | Randomised balance invariants, parallel concurrency, idempotency, immutability via direct SQL | Every build |
| Provider simulation | Phase 5–6 | Simulated timeouts, duplicates, conflicting responses, delayed webhooks | Every build |
| Load | Phase 13 | k6 or NBomber against staging | Scheduled |
| DR | Phase 13 | Backup restore and failover drills | Monthly |

## Runner

xUnit v3 on Microsoft Testing Platform (`global.json` → `test.runner`). Run everything with:

```bash
dotnet test --solution Rasch.slnx
```

## Ledger test conventions

- Every test opens its own uniquely coded accounts, so tests never share balances.
- Concurrency tests run each request in its own DI scope (own DbContext and connection), like real API requests.
- Guarantees are tested twice: through `ILedger`, and by attacking the database directly with SQL.
- Time-dependent behaviour (hold expiry) uses a controllable `TimeProvider`.

## Current coverage (Phase 2)

- Every acceptance criterion is mapped to named tests in `docs/progress/phase-completion.md`.

## Coverage from Phase 1

- Money: precision, rejection of excess precision, overflow, currency mismatch, formatting, round-trip.
- Currency registry: lookup, normalisation, rejection of unknown codes.
- Redaction: sensitive names, nested objects, dictionaries; ordinary fields untouched.
- Architecture: real assemblies respect boundaries; rules proven to reject violations; no float/double in production code.
- Integration: liveness/readiness against real dependencies; problem details; security headers; OpenAPI hidden outside Development; migrations applied to the `ledger` schema; outbox publishes with broker confirms and marks processed; failed publish backs off; domain events persisted atomically and absent after rollback.
