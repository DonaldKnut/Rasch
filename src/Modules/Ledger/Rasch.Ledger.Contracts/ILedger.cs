using Rasch.SharedKernel.Monetary;
using Rasch.SharedKernel.Results;

namespace Rasch.Ledger.Contracts;

/// <summary>
/// The only way to change financial state. Every money-moving operation is atomic, balanced per currency,
/// idempotent on its idempotency key and safe under concurrency. Posted records are never modified.
/// </summary>
public interface ILedger
{
    Task<Result<LedgerAccountDto>> OpenAccountAsync(OpenAccountRequest request, CancellationToken cancellationToken);

    Task<Result<LedgerTransactionDto>> PostTransferAsync(PostTransferRequest request, CancellationToken cancellationToken);

    Task<Result<LedgerTransactionDto>> CreatePendingTransferAsync(CreatePendingTransferRequest request, CancellationToken cancellationToken);

    Task<Result<LedgerTransactionDto>> PostPendingTransferAsync(PostPendingTransferRequest request, CancellationToken cancellationToken);

    /// <summary>Releases a hold. Voiding an already-voided hold succeeds without further effect.</summary>
    Task<Result<PendingTransferDto>> VoidPendingTransferAsync(VoidPendingTransferRequest request, CancellationToken cancellationToken);

    Task<Result<LedgerTransactionDto>> ReverseTransactionAsync(ReverseTransactionRequest request, CancellationToken cancellationToken);

    Task<Result<LedgerAccountDto>> FreezeAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken);

    Task<Result<LedgerAccountDto>> UnfreezeAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken);

    Task<Result<LedgerAccountDto>> CloseAccountAsync(Guid accountId, string reason, CancellationToken cancellationToken);

    Task<Result<LedgerAccountDto>> GetAccountAsync(Guid accountId, CancellationToken cancellationToken);

    Task<Result<LedgerAccountDto>> GetAccountByCodeAsync(string code, CancellationToken cancellationToken);

    Task<Result<AccountBalanceDto>> GetBalanceAsync(Guid accountId, CancellationToken cancellationToken);

    Task<Result<LedgerTransactionDto>> GetTransactionAsync(Guid transactionId, CancellationToken cancellationToken);

    Task<Result<PendingTransferDto>> GetPendingTransferAsync(Guid pendingTransactionId, CancellationToken cancellationToken);
}

public interface ILedgerReporting
{
    /// <param name="afterSequence">Cursor from a previous page's <see cref="AccountStatementDto.NextCursor"/>.</param>
    Task<Result<AccountStatementDto>> GetStatementAsync(Guid accountId, int limit, long? afterSequence, CancellationToken cancellationToken);

    Task<TrialBalanceDto> GetTrialBalanceAsync(Currency currency, CancellationToken cancellationToken);

    /// <summary>Recomputes every stored balance from journal entries and re-verifies that every transaction balances.</summary>
    Task<LedgerIntegrityReportDto> VerifyIntegrityAsync(CancellationToken cancellationToken);
}
