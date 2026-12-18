# Security Architecture

## Principles

Least privilege, defence in depth, separation of duties, secure by default, no sensitive data in logs, and no claim of
compliance or certification until independently established.

## Implemented in Phase 1

| Control | Implementation |
|---|---|
| Security headers | `SecurityHeadersMiddleware`: nosniff, DENY framing, no-referrer, strict CSP, COOP/CORP, `no-store` |
| No server banner | Kestrel `AddServerHeader = false`; Nginx `server_tokens off` |
| Error hygiene | RFC 9457 problem details; exception details never returned |
| Log redaction | `SensitiveDataEnricher` masks credentials, card data, PINs, BVN/NIN, tokens, including nested values |
| Rate limiting | Fixed window per client IP (in-memory; Redis-backed per-API-key in Phase 5) |
| Forwarded headers | Only trusted from configured proxy networks |
| HSTS | Enabled outside Development (TLS terminates at Nginx/load balancer) |
| Secrets | No secrets in source; dev defaults only in compose; `.env` ignored; gitleaks in CI |
| Supply chain | Central package pinning; restore fails on known-vulnerable packages; CI vulnerability gate |
| Health data | `/health/ready` exposes no error details and is restricted to internal networks at Nginx |

## Planned controls

| Area | Plan | Phase |
|---|---|---|
| Authentication | ASP.NET Core Identity for merchant users; mandatory MFA; WebAuthn for internal staff | 2 |
| API keys | Prefixed, environment-bound, stored as hashes, scoped, rotatable, last-used tracking | 2/5 |
| Authorisation | Permission-based RBAC; maker-checker for sensitive financial operations | 2/3 |
| Audit | Append-only audit log for security and financial events | 2 |
| Webhooks | HMAC-SHA256 over `timestamp.payload`, 5-minute tolerance, rotating secrets | 5 |
| Data protection | Field-level encryption for PII; key management via cloud KMS/HSM | 2+ |
| Provider credentials | Stored in a secrets manager; DB stores references only | 6 |
| Encryption at rest | Managed disk/database encryption; encrypted backups | 1→13 |
| Card data | No PAN/CVV storage; partner tokenisation keeps PCI scope minimal | 5+ |
| PINs / HSM | Never handled in application code; HSM-backed only | 12 |
| Testing | SAST/CodeQL, DAST, penetration tests, independent audit | 13 |

## Applicable frameworks (to assess, not claimed)

PCI DSS, NDPA 2023 and NDPC guidance, CBN Risk-Based Cybersecurity Framework and relevant circulars, AML/CFT/CPF
regulations, card scheme rules, SEC Nigeria rules for digital assets, ISO 27001 as an organisational target.
