# Technical Debt

| ID | Item | Why accepted | Pay down by |
|---|---|---|---|
| TD-01 | Currency registry is a static list in code | Sufficient until FX; avoids premature DB-driven config | Phase 10 (DB-backed registry with governance) |
| TD-02 | RabbitMQ publisher uses one channel guarded by a lock | Throughput adequate for current volume | When outbox throughput needs it (channel pool) |
| TD-03 | No SAST/CodeQL job yet | Foundation first | Phase 2 |
| TD-04 | No migration bundle pipeline step yet | No shared environments yet | Before first staging deploy |
| TD-05 | Rasch.Ledger.Contracts is empty | Contracts arrive with Phase 2 ledger API | Phase 2 |
