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
