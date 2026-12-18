# Outstanding Issues

| ID | Issue | Severity | Phase |
|---|---|---|---|
| OI-01 | Inbox (consumer-side de-duplication) not yet implemented; no consumers exist yet | Medium | 4 |
| OI-02 | API idempotency middleware (`Idempotency-Key`) deferred; designed in `api-standards.md`. Phase 3 endpoints are not money-moving and are naturally safe to retry or conflict-protected, but the middleware must ship before any payment endpoint. The ledger itself is already idempotent | High (before any payment POST ships) | 4 |
| OI-03 | Rate limiting is in-memory per instance; needs Redis-backed, per-API-key limits. The `auth` policy is per IP only; add per-account throttling of login attempts across instances | Medium | 5 |
| OI-04 | Worker has no health endpoint for container orchestration | Low | 4 |
| OI-05 | Abandoned outbox messages and ledger integrity violations are logged at Critical but have no metric alert yet | High | 4 |
| OI-06 | `grafana/otel-lgtm:latest` is unpinned in docker-compose (dev only) | Low | 1 |
| OI-07 | EF logs an expected error on the very first migration of each schema (history table absent) — noisy but harmless | Low | 2 |
| OI-08 | Regulatory assumptions RA-01…RA-12 require counsel review | High | Business |
| OI-09 | First payment partner not selected | High | Business |
| OI-10 | Application connects as the database owner. Production needs a separate migration role and a runtime role without DDL/TRUNCATE/trigger-disable rights, so the journal and audit-log guards cannot be bypassed | High (before staging) | 13 |
| OI-11 | Migrations run inside the API on startup; on a fresh stack the worker's first job and outbox runs can fail until they finish (it self-recovers, observed again for the new schemas). Production should run migrations as a dedicated deploy step | Low | 13 |
| OI-12 | Ledger, identity and merchant events are written to the outbox but have no consumers yet | Low | 4 |
| OI-13 | No transactional email provider. Development writes `.eml` files (`Email:PickupDirectory`); any other environment throws on send, so registration cannot be enabled until a provider is integrated | High (before any shared environment) | 4 |
| OI-14 | Only the sandbox KYB provider exists. A licensed registry / tax-ID data provider (e.g. via CAC or a licensed aggregator) must be contracted and integrated; no claim of regulatory-grade verification can be made until then. Director identity verification (KYC of individuals) is not yet modelled | High (before production onboarding) | Business / 6 |
| OI-15 | Staff authenticate with TOTP only; WebAuthn/passkeys for platform staff are planned | Medium | 13 |
| OI-16 | Password-reset requests for unknown emails return faster than for known ones (no email work), a timing side channel for enumeration. Move email sending to the outbox so both paths take the same time | Low | 4 |
| OI-17 | No endpoints yet for business profile edits, suspension (`Suspended` is modelled and enforced for API keys), session listing, or reading the audit log (`platform.audit.read`) | Medium | 4/11 |
| OI-18 | Invitation emails are sent after the invitation commits; if the send fails the invitation exists without an email (re-inviting revokes and replaces it). Move to the outbox with the other emails | Low | 4 |
