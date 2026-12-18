# Outstanding Issues

| ID | Issue | Severity | Phase |
|---|---|---|---|
| OI-01 | Inbox (consumer-side de-duplication) not yet implemented; no consumers exist yet | Medium | 4 |
| OI-02 | API idempotency middleware deferred; designed in `api-standards.md`, to be built with the first mutating endpoint | High (before any POST ships) | 2/4 |
| OI-03 | Rate limiting is in-memory per instance; needs Redis-backed, per-API-key limits | Medium | 5 |
| OI-04 | Worker has no health endpoint for container orchestration | Low | 4 |
| OI-05 | Abandoned outbox messages are logged at Critical but have no operator UI or metric alert yet | Medium | 4 |
| OI-06 | `grafana/otel-lgtm:latest` is unpinned in docker-compose (dev only) | Low | 1 |
| OI-07 | EF logs an expected error on the very first migration (history table absent) — noisy but harmless | Low | 2 |
| OI-08 | Regulatory assumptions RA-01…RA-12 require counsel review | High | Business |
| OI-09 | First payment partner not selected | High | Business |
