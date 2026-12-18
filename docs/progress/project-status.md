# Project Status

_Last updated: 2026-12-18_

**Current phase:** Phase 1 — Project Foundation (implemented, awaiting review/acceptance)
**Next phase:** Phase 2 — Core Financial Ledger

## Completed
- Phase 0 architecture package (docs in `/docs`).
- Solution structure: SharedKernel, Infrastructure, Ledger module shell, API and Worker hosts.
- Central package management pinned to the .NET 10 LTS line with transitive pinning.
- `Money`/`Currency` primitives with exact minor units.
- Module DbContext base (schema-per-module, snake_case), first Ledger migration.
- Transactional outbox: EF interceptor, `SKIP LOCKED` processor with backoff and abandonment, hosted dispatcher.
- RabbitMQ publisher with confirms and alternate exchange; Redis registration.
- Serilog with redaction; OpenTelemetry traces/metrics/logs over OTLP.
- RFC 9457 errors, security headers, rate limiting, forwarded headers, liveness/readiness.
- 59 automated tests (unit, architecture, integration with Testcontainers) passing.
- Docker Compose stack, Dockerfile, Nginx, GitHub Actions CI.

## In progress
- Phase 1 acceptance review.

## Blocked
- Phase 6 partner integration: no partner agreement yet.
- Regulatory assumptions RA-01…RA-12 unvalidated.

## Testing status
| Suite | Tests | Status |
|---|---|---|
| Unit | 41 | Passing |
| Architecture | 8 | Passing |
| Integration | 10 | Passing |
