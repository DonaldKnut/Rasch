# Phase Completion

A phase is complete only when implemented, tested, documented and its acceptance criteria are verified.

## Phase 0 — Product Discovery & Architecture
Status: **Delivered (documentation)**. Regulatory assumptions remain unvalidated by counsel.

## Phase 1 — Project Foundation
Status: **Implemented — awaiting acceptance**

| Acceptance criterion | Evidence | Result |
|---|---|---|
| Solution builds with zero warnings (warnings are errors) | `dotnet build Rasch.slnx` | Pass |
| `docker compose up` brings the stack to healthy | `/health/ready` via Nginx on :8088 | Pass (verified locally 2026-12-18) |
| Architecture test fails when a module references another module's internals | `Rule_RejectsModuleReferencingAnotherModulesInternals` | Pass |
| Real assemblies respect boundaries | `ProductionAssemblies_RespectModuleBoundaries` | Pass |
| No floating-point money anywhere in production code | `ProductionCode_DeclaresNoFloatingPointFieldsPropertiesOrSignatures` | Pass |
| Currency mismatches rejected | `MoneyTests.Add_DifferentCurrencies_IsRejected`, `Compare_…` | Pass |
| Logs contain no secrets | `SensitiveDataEnricherTests` | Pass |
| Health checks report PostgreSQL, Redis, RabbitMQ | `Ready_ReportsPostgresRedisAndRabbitMqAsHealthy` | Pass |
| Migrations applied into module schema | `Startup_AppliesAllLedgerMigrationsIntoTheLedgerSchema` | Pass |
| Outbox publishes with broker confirmation; failure backs off | `OutboxProcessorTests` | Pass |
| Domain events stored atomically with state | `DomainEventsToOutboxInterceptorTests` | Pass |
| CI pipeline defined | `.github/workflows/ci.yml` | Defined — first run pending on GitHub |

## Phase 2 — Core Financial Ledger
Status: **Implemented — awaiting acceptance**

All evidence is in `tests/Rasch.IntegrationTests/Ledger` (real PostgreSQL 17) unless noted.

| Acceptance criterion | Evidence | Result |
|---|---|---|
| Every posted journal balances | `PostTransfer_RecordsBalancedEntriesAndUpdatesBalances`, `RandomizedTransfers_KeepTrialBalanceAndJournalInAgreement` (150 random transfers, trial balance and integrity check), `TransferRulesTests` | Pass |
| …even when application code is bypassed | `Database_RejectsUnbalancedJournalEvenWhenApplicationCodeIsBypassed`, `Database_RejectsJournalWithASingleEntry` | Pass |
| Duplicate requests do not duplicate financial effects | `SameIdempotencyKey_ReplaysOriginalResultWithoutSecondEffect`, `ConcurrentDuplicates_ProduceExactlyOneFinancialEffect` (20 parallel), `SameIdempotencyKeyWithDifferentPayload_IsRejected`, `DuplicateReferenceWithDifferentKey_IsRejected` | Pass |
| Concurrent transactions cannot create incorrect balances | `ConcurrentDebits_NeverOverdrawTheAccount` (50 debits vs funds for 20), `ConcurrentOppositeDirectionTransfers_CompleteWithoutDeadlockAndConserveMoney`, `ConcurrentHoldsAndDebits_NeverExceedAvailableFunds`, `ConcurrentPostAndVoid_ExactlyOneWins`, `ConcurrentReversals_OnlyOneSucceeds` | Pass |
| Failed transactions leave no partial entries | `FailedTransfer_LeavesNoEntriesAndNoBalanceChange`, `TransferToMissingAccount_IsRejectedWithoutEffect`, `FailedTransfer_CanBeRetriedWithTheSameKeyOnceFixed` | Pass |
| Posted entries cannot be silently modified | `Database_RejectsModificationOfPostedJournal` (UPDATE/DELETE × 2 tables), `Database_RejectsTruncationOfJournal`, `Database_RejectsAppendingEntriesToCommittedTransaction`, `Reversal_RestoresBalancesAndCanOnlyHappenOnce` | Pass |
| Currency mismatches are rejected | `Transfer_InWrongCurrencyForAccount_IsRejected`, `Database_RejectsEntryWhoseCurrencyDiffersFromAccount`, `MultiCurrencyTransfer_BalancesPerCurrency`, `TransferRulesTests.ValidateEntries_BalancesEachCurrencySeparately` | Pass |
| Holds: reserve, partial post, void, expiry | `Hold_*`, `PostPending_*`, `Void_*`, `ExpiredHold_*`, `PostingAfterExpiry_*` | Pass |
| Integrity drift is detected | `IntegrityCheck_DetectsBalanceThatDriftedFromJournal` | Pass |
| Model and migrations in sync | `dotnet ef migrations has-pending-model-changes` | Pass |
| Worker jobs start and run against the Docker stack | Worker log `Ledger integrity check passed` (2026-12-18) | Pass |

Not in scope for Phase 2 (tracked): HTTP endpoints for the ledger (internal module API only; exposed through
payment flows in later phases), hot-account sharding, maker-checker adjustments.
