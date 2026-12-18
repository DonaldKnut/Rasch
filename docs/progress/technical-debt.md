# Technical Debt

| ID | Item | Why accepted | Pay down by |
|---|---|---|---|
| TD-01 | Currency registry is a static list in code | Sufficient until FX; avoids premature DB-driven config | Phase 10 (DB-backed registry with governance) |
| TD-02 | RabbitMQ publisher uses one channel guarded by a lock | Throughput adequate for current volume | When outbox throughput needs it (channel pool) |
| TD-03 | No SAST/CodeQL job yet | Foundation first | Phase 4 |
| TD-04 | No migration bundle pipeline step yet | No shared environments yet | Before first staging deploy |
| TD-05 | ~~Rasch.Ledger.Contracts is empty~~ | Resolved in Phase 2 | — |
| TD-06 | Hot accounts (platform fee revenue, partner settlement) are single rows; every transfer touching them serialises on one lock | Correct and simple; contention only matters at volume | Phase 13 load testing: shard into N sub-accounts with a sweep |
| TD-07 | Ledger commands own their database transaction; other modules cannot yet commit their own state atomically with a ledger posting | No consuming module exists yet; outbox events give eventual consistency | Phase 4 (payments): shared connection/transaction or saga with idempotent ledger calls |
| TD-08 | No cryptographic hash chain over journal entries | Triggers plus least-privilege roles (OI-10) cover tampering by the application; a chain adds evidence against DBA tampering | Before production launch |
| TD-09 | Integrity check scans all entries | Fine at current volume | Incremental checkpoints when the journal grows large |
| TD-10 | ASP.NET Data Protection keys (which encrypt TOTP secrets) are stored unwrapped in `identity.data_protection_keys` | Keeps secrets out of plain columns now; KMS integration needs a cloud decision | Before production: wrap the key ring with a cloud KMS/HSM key |
| TD-11 | Every authenticated request looks up the session or API key in PostgreSQL (with throttled last-used writes) | Simple and immediately consistent on revocation | When auth lookups show up in profiles: short-TTL Redis cache with revocation broadcast |
| TD-12 | Emails are sent inline from request handlers | No email provider yet (OI-13) | Phase 4: send through the outbox for retries and constant-time responses |
| TD-13 | The member list calls `IUserDirectory` once per member | Teams are small | Add a batch lookup to `IUserDirectory` |
| TD-14 | KYB approval opens ledger accounts in a separate transaction before the case is committed (idempotent, so retries are safe) | No cross-module transaction support yet (see TD-07) | With TD-07: shared transaction or outbox-driven account opening |
| TD-15 | Supported onboarding countries (NG, GH, KE) and their settlement currencies are a static map | Matches current scope | Move to governed configuration with the currency registry (TD-01) |
