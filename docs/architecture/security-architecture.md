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

## Implemented in Phase 3

### Credentials

One authentication scheme (`Rasch`) reads `Authorization: Bearer <token>`. Every token is 32 random bytes
(base64url) behind a type prefix, and only its SHA-256 hash is stored, so a database leak yields no usable
credential. High-entropy random secrets need no slow hash.

| Prefix | Credential | Lifetime |
|---|---|---|
| `rss_` | User session | Pending (password only): 10 min. Full: 12 h absolute, 30 min idle |
| `rk_test_` | Sandbox API key | Until revoked |
| `rk_live_` | Production API key | Until revoked |

A host accepts only the key prefix of its own environment (`Platform:Environment`), and the stored environment must
match as well.

### Users

| Control | Implementation |
|---|---|
| Passwords | ASP.NET Core `PasswordHasher` (PBKDF2, transparent rehash); NIST SP 800-63B policy: 12–128 chars, common and email-derived passwords rejected, no composition rules |
| Email verification | Required before sign-in; single-use hashed token, 24 h |
| MFA | Mandatory TOTP (RFC 6238, SHA-1, 6 digits, 30 s, ±1 step). Secret encrypted with ASP.NET Data Protection (key ring in the `identity` schema, see TD-10). Each accepted step is recorded so codes cannot be replayed. Ten single-use recovery codes, stored hashed |
| Session elevation | Completing MFA revokes the pending session and issues a new token, so a token captured before MFA never gains access. A pending session can reach only the MFA and logout endpoints |
| Brute force | 5 failures (password or MFA) lock the account for 15 min and revoke its sessions; per-IP `auth` rate-limit policy on credential endpoints |
| Enumeration | Registration and password-reset requests always return 202; an existing address gets an "account exists" email instead. Login runs a dummy hash for unknown emails and returns the same error as a wrong password |
| Session revocation | Logout; password change revokes all other sessions; password reset revokes all sessions; lockout revokes all sessions |
| Platform staff | Roles `platform_admin` and `compliance_officer`, assignable only by `platform.users.manage` holders (never to oneself). Platform claims are issued only on MFA-verified sessions. The first admin is bootstrapped by configured email only while no admin exists |

### Authorisation

Decisions are made against permissions (`Rasch.Identity.Contracts.Permissions`), never role names.
- **Merchant roles.** Owner, admin, developer, finance and viewer map to business permissions. A user's permission
  on `/v1/businesses/{businessId}/…` comes from their membership role in that business.
- **API keys.** A key acts only on its own business, only within its scopes, and not while the business is
  suspended. On production it also requires an Active business. Scopes must be API-key-grantable (team, KYB and
  credential management stay interactive-only) and held by the creating user.
- **Ownership.** Only owners grant, change or remove the owner role. The last owner cannot be removed; changes lock
  the business row, so concurrent demotions are safe.
- **KYB decisions.** These require `platform.kyb.review`. A reviewer who belongs to the business is refused
  (separation of duties). Approving despite failed checks requires a written justification, and the override is
  audited.

### Audit log

Every module schema has an `audit_log` table. Database triggers reject UPDATE, DELETE and TRUNCATE. Entries record
the action, outcome, actor, target, IP address, user agent and correlation id. The `details` field must never hold
secrets: tokens, passwords and codes are never written there. Business operations write their audit entry in the
same transaction as the state change.

## Planned controls

| Area | Plan | Phase |
|---|---|---|
| Staff authentication | WebAuthn/passkeys for platform staff in addition to TOTP | 13 |
| API keys | Rotation with overlap window; per-key rate limits | 5 |
| Authorisation | Maker-checker for sensitive financial operations | 4+ |
| Audit | Read API for `platform.audit.read`; export to WORM storage | 11 |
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
