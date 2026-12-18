# System Architecture

## Style

A **modular monolith**: two deployables (`Rasch.Api`, `Rasch.Worker`) built from strictly bounded modules.
Microservices are deliberately deferred until scale, team structure or operational isolation justifies them
(ADR-001). Every module is designed so it can be extracted later without rewriting its domain.

## Boundaries

| Rule | Enforcement |
|---|---|
| One PostgreSQL schema per module; no cross-schema joins or foreign keys | Separate `DbContext` per module (`ModuleDbContext`) |
| Modules reference other modules only through `*.Contracts` | `Rasch.ArchitectureTests` on compiled assemblies |
| `SharedKernel` and `*.Contracts` carry no infrastructure dependencies | `Rasch.ArchitectureTests` |
| No floating-point types in production signatures | `Rasch.ArchitectureTests` |
| Cross-module async communication via transactional outbox → RabbitMQ → inbox | `Rasch.Infrastructure.Outbox` |

The **Ledger** is the exception to "async between modules": postings that must be atomic with a state change are made
synchronously inside the same database transaction while modules share a database. The Ledger API is designed as
reserve → commit/void (two-phase) so it can become a remote call when extracted (ADR-006).

## Module map

```mermaid
flowchart TB
  subgraph Channels
    API[Public / Merchant API]
    OPS[Operations API]
    ATM[ATM channel - future]
    CHAIN[Blockchain channel - future]
  end
  IAM[Identity & Access]
  MER[Merchants & Onboarding]
  PAY[Payments]
  TXN[Transaction Processing]
  RISK[Risk & Compliance]
  ROUTE[Routing]
  CONN[Connectivity / provider adapters]
  LEDGER[(Ledger)]
  FX[FX & Liquidity]
  RECON[Settlement & Reconciliation]
  NOTIF[Webhooks & Notifications]
  AI[AI service - Python, read-only]
  RO[(Read replica / analytics)]

  API --> IAM
  API --> PAY
  OPS --> IAM
  PAY --> MER
  PAY --> TXN
  ATM --> TXN
  CHAIN --> CONN
  TXN --> RISK
  TXN --> ROUTE
  ROUTE --> CONN
  TXN --> LEDGER
  FX --> LEDGER
  RECON --> LEDGER
  RECON --> CONN
  TXN -. events .-> NOTIF
  TXN -. events .-> RECON
  LEDGER -. replication .-> RO
  AI --> RO
```

- **Ledger** depends on nothing but the shared kernel. It knows accounts, transfers and currencies — not payments.
- **Connectivity** never touches the ledger; it translates provider protocols to internal commands/events.
- **AI** has no write path: read replica plus an allow-listed set of read-only tools.

## Runtime components

| Component | Role | Authoritative? |
|---|---|---|
| PostgreSQL | All module state, ledger, outbox/inbox | **Yes** (only source of financial truth) |
| Redis | Cache, distributed rate limiting, short-lived coordination | Never |
| RabbitMQ | Integration events (publisher confirms, durable, alternate exchange for unrouted) | Never |
| Nginx | TLS termination, request limits, header normalisation | — |
| OpenTelemetry → Grafana stack | Traces, metrics, logs | — |

## Request path (Phase 1)

Nginx → Kestrel → forwarded headers → exception handler (RFC 9457) → status-code problem details → security headers →
request logging (redacted) → rate limiter → endpoint.

## Evolution triggers

| Trigger | Change |
|---|---|
| Sustained ledger write contention | Hot-account sharding, then dedicated ledger database |
| Multiple independent consumers / replay requirements | Introduce Kafka alongside RabbitMQ |
| Team ownership boundaries or isolation needs | Extract module into a service using its Contracts as the API |
| Licensed ATM operations | Separate ATM channel service with HSM integration |
