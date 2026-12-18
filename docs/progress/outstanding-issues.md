# Outstanding Issues

| ID | Issue | Severity | Phase |
|---|---|---|---|
| OI-01 | Inbox (consumer-side de-duplication) not yet implemented; no consumers exist yet | Medium | 4 |
| OI-02 | API idempotency middleware deferred; designed in `api-standards.md`, to be built with the first mutating endpoint. The ledger itself is already idempotent | High (before any POST ships) | 4 |
| OI-03 | Rate limiting is in-memory per instance; needs Redis-backed, per-API-key limits | Medium | 5 |
| OI-04 | Worker has no health endpoint for container orchestration | Low | 4 |
| OI-05 | Abandoned outbox messages and ledger integrity violations are logged at Critical but have no metric alert yet | High | 4 |
| OI-06 | `grafana/otel-lgtm:latest` is unpinned in docker-compose (dev only) | Low | 1 |
| OI-07 | EF logs an expected error on the very first migration (history table absent) — noisy but harmless | Low | 2 |
| OI-08 | Regulatory assumptions RA-01…RA-12 require counsel review | High | Business |
| OI-09 | First payment partner not selected | High | Business |
| OI-10 | Application connects as the database owner. Production needs a separate migration role and a runtime role without DDL/TRUNCATE/trigger-disable rights, so the journal guards cannot be bypassed | High (before staging) | 13 |
| OI-11 | Migrations run inside the API on startup; on a fresh stack the worker's first job run can fail until they finish (it self-recovers). Production should run migrations as a dedicated deploy step | Low | 13 |
| OI-12 | Ledger events are written to the outbox but have no consumers yet | Low | 4 |
