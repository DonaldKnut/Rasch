# Business Domain Model

## Bounded contexts

| Context | Core concepts | Owns |
|---|---|---|
| Identity & Access | User, Credential, MfaFactor, Session, Device, Role, Permission, ApiKey | `identity` schema |
| Merchants | Business, MerchantAccount, KybCase, VerificationCheck, TeamMember, WebhookEndpoint | `merchants` schema |
| Ledger | LedgerAccount, JournalTransaction, JournalEntry, PendingTransfer, AccountBalance, AdjustmentRequest | `ledger` schema |
| Transactions | Transaction, StateTransition, ProviderAttempt, RecoveryTask | `transactions` schema |
| Payments | PaymentIntent, Refund, Payout, PaymentLink, CheckoutSession | `payments` schema |
| Connectivity | Provider, ProviderCapability, CredentialReference, InboundWebhook | `connectivity` schema |
| Routing | RoutingPolicy, RoutingDecision | `routing` schema |
| Reconciliation | StatementImport, StatementLine, Match, Exception, Settlement, DailyClose | `reconciliation` schema |
| FX & Liquidity | Quote, RateSource, Conversion, LiquidityPosition | `fx` schema |
| Risk & Compliance | Rule, RiskAssessment, Alert, Case, Decision | `risk` schema |

## Shared kernel

- `Currency` — registry entry with exact minor-unit precision (NGN 2, USDC 6). Unknown codes are rejected.
- `Money` — `long` minor units + `Currency`; checked arithmetic; currency mismatch throws.
- `Result` / `Error` — expected business failures with stable error codes.
- `AggregateRoot`, `DomainEvent` — aggregates raise events; infrastructure writes them to the outbox atomically.

## Key distinctions the model must preserve

1. **Obligation vs. settlement.** A ledger entry records an obligation or claim. Settlement is only recognised when
   reconciliation matches an external statement or confirmation.
2. **Customer/merchant money vs. platform money.** Merchant balances are liabilities; fees are revenue; partner
   balances are receivables. They never share an account.
3. **Currencies never mix.** An account has exactly one currency; a journal must balance per currency; conversion is
   an explicit FX transaction with rate, fee, source, timestamp and reference.
4. **Transaction state vs. accounting.** The Transactions module owns lifecycle state; the Ledger owns money.
   A state transition that has financial effect posts to the ledger in the same database transaction.
5. **Unknown is a state.** A timeout produces `Unknown`, resolved only by inquiry or reconciliation.

## Transaction lifecycle

```mermaid
stateDiagram-v2
  [*] --> Created
  Created --> Submitted
  Submitted --> Processing
  Processing --> Succeeded
  Processing --> Failed
  Processing --> Unknown
  Unknown --> Succeeded: inquiry / reconciliation
  Unknown --> Failed: inquiry / reconciliation
  Succeeded --> Settled: settlement confirmed
  Settled --> PartiallyRefunded
  Settled --> Refunded
  PartiallyRefunded --> Refunded
  Succeeded --> Reversed
  Settled --> Reversed
```

Failover to another provider is only allowed from `Failed` (definitive) — never from `Unknown`.
