# User Workflows (MVP)

## Merchant onboarding
1. Owner signs up with email + password, enrols MFA.
2. Creates a business profile; sandbox keys issued immediately.
3. Submits KYB data; verification runs through an approved provider (documents held by the provider where possible).
4. Compliance reviews flagged cases; decision recorded with reason.
5. On approval, live keys can be created and payouts enabled within limits.

## Collecting a payment (bank transfer)
1. Merchant calls `POST /v1/payments` with amount, currency, reference, `Idempotency-Key`.
2. Rasch allocates a virtual account through the partner and returns payment instructions.
3. Customer transfers funds.
4. Partner webhook arrives → verified, de-duplicated, recorded → transaction `Succeeded`; ledger credits merchant **pending**.
5. Merchant receives `payment.succeeded` webhook and calls `GET /v1/payments/{id}` to confirm.
6. Partner settlement reconciled → merchant funds move from **pending** to **available**.

## Payout
1. Merchant calls `POST /v1/payouts` with idempotency key.
2. Risk rules and limits evaluated; available balance reserved via pending transfer.
3. Instruction sent to provider; on timeout → `Unknown` → inquiry until definitive.
4. Success posts the reservation; failure voids it and restores availability.

## Manual adjustment (operations)
1. Operator A proposes an adjustment with evidence.
2. Operator B (different person, required permission) approves or rejects.
3. Approval posts a balanced journal referencing the request; everything is audited.
