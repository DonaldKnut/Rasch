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

## Phase 3 — Identity & Merchants
Status: **Implemented — awaiting acceptance**

Evidence is in `tests/Rasch.IntegrationTests/{Identity,Merchants,Persistence}` (full HTTP pipeline against real
PostgreSQL 17) and `tests/Rasch.UnitTests/{Identity,Merchants}`.

| Acceptance criterion | Evidence | Result |
|---|---|---|
| Users register, verify email and must enrol MFA before any protected action | `NewUser_CompletesRegistrationVerificationAndMfa`, `Login_RequiresAVerifiedEmail`, `PendingMfaSession_CannotReachProtectedEndpoints` | Pass |
| Responses never reveal whether an email is registered | `Register_DoesNotRevealWhetherAnEmailIsTaken`, `Login_UnknownEmailAndWrongPassword_AreIndistinguishable`, `PasswordReset_IsEnumerationSafeAndRevokesAllSessions` | Pass |
| TOTP is standards-compliant and codes cannot be replayed | `TotpTests` (RFC 6238 vectors, window, replay), `TotpCode_CannotBeReplayed` | Pass |
| Brute force is contained | `RepeatedWrongPasswords_LockTheAccount`, `RepeatedWrongMfaCodes_LockTheAccountAndRevokeThePendingSession` | Pass |
| A pre-MFA token never becomes a full session | `MfaChallenge_IssuesANewTokenAndRetiresThePendingOne` | Pass |
| Recovery codes are single-use | `RecoveryCode_WorksExactlyOnce` | Pass |
| Sessions can be revoked | `Logout_RevokesTheSession`, `PasswordChange_KeepsCurrentSessionAndRevokesOthers` | Pass |
| Authorisation is permission-based and least-privilege | `PermissionCatalogTests`, `Viewers_CannotManageKeys`, `NonMembers_CannotSeeABusiness`, `ReviewQueue_IsStaffOnly`, `PlatformRoleChanges_RequirePlatformPermission` | Pass |
| API keys: hashed, shown once, scoped, business-bound, revocable, capped | `SandboxKey_AuthenticatesAsTheBusinessUntilRevoked`, `Keys_CannotCarryInteractiveOnlyScopes`, `Keys_CannotExceedTheCreatorsOwnPermissions`, `Keys_CannotActOnOtherBusinessesOrManageCredentials`, `ActiveKeysPerBusiness_AreCapped` | Pass |
| Sandbox and production credentials never mix; live keys need a verified business | `Production_LiveKeysRequireAVerifiedBusinessAndEnvironmentsDoNotMix` | Pass |
| Team management protects ownership | `Admins_CannotGrantOrRemoveOwnership`, `LastOwner_CannotBeDemotedOrRemoved`, `ConcurrentOwnerDemotions_NeverLeaveTheBusinessWithoutAnOwner` | Pass |
| Invitations only work for the invited, verified email, once | `Invitation_CanOnlyBeAcceptedOnceByTheInvitedEmail` | Pass |
| KYB: complete data required; human decision; separation of duties; overrides justified | `Submit_RequiresCompleteDetails`, `Reviewers_CannotDecideCasesForTheirOwnBusiness`, `ApprovingDespiteFailedChecks_RequiresAJustification`, `InformationRequest_ReopensTheCaseForTheMerchant` | Pass |
| Approval activates the business and opens ledger accounts exactly once | `Approval_ActivatesTheBusinessAndOpensItsLedgerAccounts`, `Approval_IsSafeToRetryWhenLedgerAccountsAlreadyExist` | Pass |
| Security events are audited without secrets; audit log is tamper-resistant | `SecurityEvents_AreAuditedWithoutSecrets`, `AuditLog_IsAppendOnly` (identity, merchants, ledger × UPDATE/DELETE/TRUNCATE) | Pass |
| Module boundaries hold | `ProductionAssemblies_RespectModuleBoundaries` (Identity ↔ Merchants via contracts only) | Pass |
| Models and migrations in sync | `has-pending-model-changes` for Ledger, Identity, Merchants (also in CI) | Pass |
| Docker stack migrates and reports healthy | `/health/ready` lists ledger, identity, merchants databases (2026-12-18) | Pass |

Not in scope for Phase 3 (tracked in outstanding issues): WebAuthn for staff, real email and KYB providers,
business profile editing and suspension endpoints, audit-log read API, session listing.

## Phase 4 — Transaction Processing
Status: **Implemented — awaiting acceptance**

Evidence is in `tests/Rasch.IntegrationTests/Transactions` (real PostgreSQL via the API factory),
`tests/Rasch.UnitTests/Transactions`, and platform health checks.

| Acceptance criterion | Evidence | Result |
|---|---|---|
| Payout reserves funds then succeeds with balanced ledger entries | `Payout_ReservesFunds_ThenSucceedsAndPostsBalancedEntries` | Pass |
| Insufficient funds fails without a hold; idempotent replay returns the same failure | `InsufficientFunds_FailsWithoutReserving_AndReplaysTheSameOutcome` | Pass |
| Idempotency key replays same request and rejects a different body | `IdempotencyKey_ReplaysSameRequest_AndRejectsDifferentOne` | Pass |
| Concurrent duplicate payouts produce one transaction and one hold | `ConcurrentDuplicates_CreateOneTransactionAndOneHold` | Pass |
| Provider rejection fails the payout and releases reserved funds | `ProviderRejection_FailsThePayoutAndReleasesFunds` | Pass |
| Timeout / exception → Unknown; funds stay held; inquiry resolves without resubmitting | `Timeout_IsUnknown_FundsStayHeld_UntilInquiryConfirmsSuccess`, `ProviderException_IsNeverTreatedAsFailure`, `Timeout_ThenInquiryReportsFailure_ReleasesFunds` | Pass |
| Unresolvable outcomes escalate to operators without releasing or resending | `UnresolvableOutcome_EscalatesToOperators_WithoutReleasingOrResending` | Pass |
| Provider reports resolve pending payouts; contradictions are flagged, not applied | `ProviderReport_ResolvesPendingPayout_AndContradictionIsFlaggedNotApplied` | Pass |
| Concurrent workers send each payout exactly once | `ConcurrentWorkers_SendEachPayoutExactlyOnce` | Pass |
| Collections post to pending; settlement moves net to available; settlement is idempotent | `InboundCredit_PostsToPending_AndSettlementMakesFundsAvailable` | Pass |
| Provider reference uniqueness and concurrent duplicate credits | `ProviderReference_ReplaysSameCredit_AndRejectsDifferentAmount`, `ConcurrentDuplicateCredits_CreateOneTransactionAndOnePosting` | Pass |
| Fee cap, fee-only collections, and per-business fee overrides | `FeeCap_Applies_AndFeeOnlyCollection_SettlesWithoutMovingNet`, `FeeOverride_ChangesPriceOfNewTransactions_NotExistingOnes` | Pass |
| Lifecycle transitions and fee arithmetic are unit-tested | `TransactionLifecycleTests`, `FeeRuleTests`, `ProviderAttemptTests` | Pass |
| Readiness includes the transactions database | `Ready_ReportsPostgresRedisAndRabbitMqAsHealthy` | Pass |
| Models and migrations in sync | `has-pending-model-changes` for Transactions (also in CI) | Pass |
| Module boundaries hold | `ProductionAssemblies_RespectModuleBoundaries` | Pass |

Not in scope for Phase 4 (tracked): merchant-facing `/v1/payments` and `/v1/payouts` HTTP API and HTTP
`Idempotency-Key` middleware (Phase 5), real payment partners (Phase 6), inbox consumers, email-via-outbox,
worker health endpoint, metric alerts for attention / abandoned outbox.
