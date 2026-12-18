# Coding Standards

## Language and build
- C# latest, nullable reference types on, implicit usings on, **warnings are errors**, `latest-recommended` analyzers.
- Arithmetic is checked (`CheckForOverflowUnderflow`). Overflow throws; it never wraps.
- File-scoped namespaces; private fields `_camelCase`; explicit types for built-ins.
- Package versions live only in `Directory.Packages.props`. Introducing a library requires stating its purpose in the PR and, if architectural, an ADR.

## Money
- Use `Money` (long minor units + `Currency`). Never `float`, `double` or `Half` — enforced by architecture tests.
- `decimal` only for rates and percentages; rounding is explicit and recorded.
- Never compare or combine different currencies; `Money` throws `CurrencyMismatchException`.

## Modules
- A module references other modules only through their `*.Contracts` assembly.
- Each module owns one schema; no cross-schema joins or foreign keys.
- Domain logic lives in the module's domain/application code, never in endpoints, controllers or UI.
- Endpoints: validate input, call one application operation, map the result. Nothing else.

## Persistence
- Financial operations use explicit transactions. No provider-level automatic retries.
- Never adjust balances directly; only through ledger operations.
- Raw SQL only when EF cannot express it (e.g. `FOR UPDATE SKIP LOCKED`), parameterised, with identifiers from code constants only.
- Migrations are reviewed like code; CI fails if the model has un-migrated changes.

## Errors
- Expected business failures return `Result`/`Error` with a stable `code`.
- Exceptions are for broken invariants and unexpected faults.
- APIs return RFC 9457 problem details; never exception messages or stack traces.

## Async, cancellation, time
- Async all the way; accept and pass `CancellationToken`.
- Use `TimeProvider`, never `DateTime.Now`/`UtcNow` in domain logic. Store `timestamptz` in UTC.
- Outbound calls have explicit timeouts. A timeout is an unknown outcome, not a failure.

## Logging
- Message templates only (`"Paid {PaymentId}"`), never string interpolation into log messages.
- Never log credentials, card data, PINs, BVN/NIN, full account numbers or request bodies. The redaction enricher is a safety net, not permission.
- High-frequency logs use `[LoggerMessage]` source generation.

## Tests
- Tests are written with the code. Financial code requires invariant, idempotency and concurrency tests on real PostgreSQL.
- Naming: `Method_Scenario_ExpectedOutcome`.
- Never mark a feature complete without passing tests and documented acceptance criteria.
