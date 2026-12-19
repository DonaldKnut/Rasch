# Feature Roadmap

The order below includes one approved change from the original brief: the **Ledger is built before Identity**
(it is the highest-risk component and depends only on opaque owner IDs).

| Phase | Name | Key outcomes | Status |
|---|---|---|---|
| 0 | Discovery & architecture | PRD, domain model, architecture, ADRs, regulatory register | Done (docs) |
| 1 | Project foundation | Solution, infrastructure building blocks, outbox, observability, CI, Docker | Delivered |
| 2 | Core financial ledger | Accounts, journals, two-phase transfers, balances, reversals, fee arithmetic (`MultiplyByRate`, `Allocate`, multi-leg fee postings), invariant tests. Merchant fee schedules move to Phase 4 | **In review** |
| 3 | Identity & merchants | Users, MFA, RBAC, businesses, KYB abstraction, API keys, audit log | **In review** |
| 4 | Transaction processing | State machine, idempotency, provider attempts, recovery, events | **In review** |
| 5 | Merchant APIs & portals | Payments API, webhooks, payment links, simulator, dashboard, developer portal | Next |
| 6 | First real partner | One licensed partner: collections, payouts, webhooks, reconciliation | Blocked on partner agreement |
| 7 | Routing & multi-provider | Capability registry, health, circuit breakers, routing policies | Planned |
| 8 | Settlement & treasury | Statement ingestion, matching, settlement, daily close, liquidity | Planned |
| 9 | Risk & AI | Rules engine, cases, anomaly detection, read-only AI assistant | Planned |
| 10 | Cross-border & FX | Quotes, conversions, international adapters | Blocked on licences |
| 11 | Blockchain settlement | Chain adapters, confirmations, custody integration | Blocked on SEC/CBN position |
| 12 | ATM infrastructure | Research & design only until licences, sponsor bank, HSM | Research |
| 13 | Production hardening | Audits, pentests, DR, HA, runbooks, regulatory reporting | Continuous |

Commercial and legal work for Phase 6 (partner selection, contracts, certification) should start now; it is on the
critical path.
