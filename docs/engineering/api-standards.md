# API Standards

## General
- REST, resource-oriented, versioned by path: `/v1/...`. Published versions change only in backward-compatible ways.
- JSON with `snake_case` fields. Timestamps RFC 3339 UTC. IDs are opaque prefixed strings (`pay_…`, `po_…`).
- HTTPS only.

## Money
- `{"amount": 1000000, "currency": "NGN"}` — integer minor units plus ISO 4217 (or registered asset) code.
- No decimal amounts in the public API.

## Idempotency
- `Idempotency-Key` header **required** on every POST with financial effect.
- Same key + same body → original response replayed (≥ 24 h retention).
- Same key + different body → `422` with `code: idempotency_key_reused`.
- In-flight duplicate → `409` with `code: request_in_progress`.

## Authentication
- Secret keys `sk_test_…` / `sk_live_…` (server-side only), publishable keys `pk_…` (checkout).
- Keys are environment-bound; a test key is rejected by production and vice versa.
- Dashboards use a backend-for-frontend with HttpOnly, Secure, SameSite cookies.

## Errors (RFC 9457)
```json
{
  "type": "https://docs.rasch.example/errors/insufficient_funds",
  "title": "Insufficient available balance.",
  "status": 422,
  "code": "insufficient_funds",
  "traceId": "00-…",
  "instance": "/v1/payouts"
}
```
`code` values are stable and documented in the error reference.

## Pagination
Cursor-based: `?limit=50&starting_after=pay_…`; responses include `has_more`.

## Webhooks
- `Rasch-Signature: t=<unix>,v1=<hex hmac-sha256(secret, t + "." + body)>`; receivers reject if |now − t| > 300 s.
- Each event has a unique `id`; delivery is at-least-once; receivers must de-duplicate.
- Retries with exponential backoff for ~3 days; manual replay from the dashboard.
- Webhooks are notifications: fetch the resource for authoritative state.

## Rate limits
`429` with `Retry-After` and problem details `code: rate_limited`.

## Initial endpoints (Phase 5)
`POST /v1/payments`, `GET /v1/payments/{id}`, `POST /v1/payments/{id}/verify`, `POST /v1/refunds`,
`POST /v1/payouts`, `GET /v1/balances`, `GET /v1/settlements`, `GET /v1/events`, `POST /v1/webhook_endpoints`.
