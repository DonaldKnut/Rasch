# Deployment Guide

## Environments

| Environment | Purpose | Data |
|---|---|---|
| dev | Local `docker compose` | Disposable |
| staging | Pre-production verification | Synthetic |
| sandbox | Merchant integration testing; simulated providers | Synthetic, merchant-visible |
| production | Real money | Real |

Sandbox and production are **separate deployments** with separate databases, secrets, keys and networks (ADR-008).

## Local

```bash
docker compose up -d --build
curl http://localhost:8088/health/ready
```

Development applies migrations automatically on API start-up (`Database:ApplyMigrationsOnStartup=true`).

## Build artefacts

```bash
docker build -f deploy/docker/Dockerfile --build-arg PROJECT=Rasch.Api -t rasch-api:<sha> .
docker build -f deploy/docker/Dockerfile --build-arg PROJECT=Rasch.Worker -t rasch-worker:<sha> .
```

Images run as non-root on the ASP.NET 10 runtime image, listening on 8080.

## Migrations outside Development

Never migrate on application start in shared environments. Generate and run a migration bundle as a gated step:

```bash
dotnet ef migrations bundle --project src/Modules/Ledger/Rasch.Ledger --startup-project src/Hosts/Rasch.Api \
  --context LedgerDbContext -o efbundle-ledger
./efbundle-ledger --connection "<from secrets manager>"
```

## Configuration

All secrets come from environment variables injected by the secrets manager:
`ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `ConnectionStrings__RabbitMq`,
`OTEL_EXPORTER_OTLP_ENDPOINT`, `ReverseProxy__KnownNetworks__0`.

PostgreSQL connections outside local development must use `SSL Mode=VerifyFull` with the server CA configured.
Local connection strings set `Gss Encryption Mode=Disable` because the runtime image has no Kerberos libraries.

Local host ports default to 8088 (API via Nginx) and 55432 (PostgreSQL) to avoid common collisions; override them in `.env` (see `.env.example`).

## Initial production plan (to validate)

- Hosting: Nigerian data centre or hybrid (primary database in-country) pending data-residency advice (RA-10).
- Linux VMs or managed containers behind Nginx/WAF with TLS 1.2+.
- PostgreSQL primary + synchronous standby, PITR, encrypted backups, monthly restore tests.
- RabbitMQ quorum queues (3 nodes); Redis with persistence disabled (non-authoritative).
- Centralised logs/metrics/traces via OTLP; alerting on outbox backlog, abandoned messages, health failures.
