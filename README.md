# Rasch

Financial infrastructure for African businesses: one API and one authoritative double-entry ledger to collect, hold,
move, convert and reconcile money, with progressively owned connectivity to banks and payment rails.

> Status: **Phase 4 — Transaction processing** (awaiting acceptance). Ledger, identity, merchants and the
> payout/collection engine are implemented. Merchant-facing Payments HTTP API is Phase 5.
> See [`docs/progress/project-status.md`](docs/progress/project-status.md).

## Repository layout

```
src/
  BuildingBlocks/
    Rasch.SharedKernel/      Money, Currency, Result/Error, domain primitives (no infrastructure dependencies)
    Rasch.Infrastructure/    Outbox, RabbitMQ, Redis, EF Core conventions, logging, telemetry, health, web pipeline
  Modules/
    Ledger/                  Double-entry ledger (schema "ledger")
    Identity/                Users, sessions, MFA, RBAC
    Merchants/               Businesses, teams, API keys, KYB
    Transactions/            Payouts, collections, fees, provider attempts, recovery
  Hosts/
    Rasch.Api/               HTTP API (auth, merchants, platform transaction ops)
    Rasch.Worker/            Outbox dispatch, ledger jobs, transaction processing engine
tests/
  Rasch.UnitTests/           Fast tests, no I/O
  Rasch.ArchitectureTests/   Module-boundary and money-type rules enforced on compiled assemblies
  Rasch.IntegrationTests/    Real PostgreSQL, Redis and RabbitMQ via Testcontainers
  Rasch.Ledger.Tests/        Ledger domain invariant tests
deploy/                      Dockerfile, Nginx config
docs/                        Architecture, product, regulatory, engineering and progress documentation
```

## Prerequisites

- .NET SDK 10.0.1xx (see `global.json`)
- Docker (required for integration tests and the local stack)

## Run the whole stack

```bash
docker compose up -d --build
curl http://localhost:8088/health/live
curl http://localhost:8088/health/ready
```

| Service | URL |
|---|---|
| API (through Nginx) | http://localhost:8088 |
| RabbitMQ management | http://localhost:15672 (rasch / rasch_dev_only) |
| Grafana (traces, metrics, logs) | http://localhost:3000 |

## Run the API from source

```bash
docker compose up -d postgres redis rabbitmq observability
dotnet run --project src/Hosts/Rasch.Api      # http://localhost:5xxx, API reference at /scalar
dotnet run --project src/Hosts/Rasch.Worker
```

## Build and test

```bash
dotnet build Rasch.slnx           # warnings are errors
dotnet test --solution Rasch.slnx # unit + architecture + integration (Docker required)
```

## Migrations

Each module owns its schema and its migrations.

```bash
dotnet tool restore
dotnet ef migrations add <Name> \
  --project src/Modules/Ledger/Rasch.Ledger \
  --startup-project src/Hosts/Rasch.Api \
  --context LedgerDbContext \
  --output-dir Persistence/Migrations
```

Development applies migrations on API start-up. Other environments must run a reviewed migration bundle as a
separate deployment step (see `docs/engineering/deployment-guide.md`).

## Non-negotiables

Money is integer minor units, never floating point. Posted ledger entries are immutable. A provider response,
a webhook or an internal ledger entry is never by itself proof that money has settled. AI never executes financial
actions. Read [`docs/engineering/coding-standards.md`](docs/engineering/coding-standards.md) before contributing.
