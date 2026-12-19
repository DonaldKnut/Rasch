using Microsoft.EntityFrameworkCore;
using Rasch.SharedKernel.Results;
using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Rasch.Transactions.Persistence;

namespace Rasch.Transactions.Application;

/// <summary>Read-only views for platform operations staff.</summary>
internal sealed class TransactionOperations
{
    private const int MaxListSize = 200;

    private readonly TransactionsDbContext _db;

    public TransactionOperations(TransactionsDbContext db)
    {
        _db = db;
    }

    public async Task<Result<TransactionDetailDto>> GetDetailAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        Transaction? transaction = await _db.Transactions.AsNoTracking()
            .Include(t => t.Attempts)
            .SingleOrDefaultAsync(t => t.Id == transactionId, cancellationToken);
        if (transaction is null)
        {
            return Result.Failure<TransactionDetailDto>(TransactionErrors.NotFound(transactionId));
        }

        List<StateTransition> history = await _db.StateTransitions.AsNoTracking()
            .Where(s => s.TransactionId == transactionId)
            .OrderBy(s => s.Sequence)
            .ThenBy(s => s.OccurredAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        return Result.Success(new TransactionDetailDto(
            TransactionMapping.ToDto(transaction),
            transaction.AttentionReason,
            transaction.HoldLedgerTransactionId,
            transaction.LedgerTransactionId,
            transaction.SettlementLedgerTransactionId,
            transaction.NextActionAt,
            history.Select(TransactionMapping.ToDto).ToList(),
            transaction.Attempts.OrderBy(a => a.Number).Select(TransactionMapping.ToDto).ToList()));
    }

    public async Task<IReadOnlyList<TransactionDto>> ListRequiringAttentionAsync(CancellationToken cancellationToken)
    {
        List<Transaction> transactions = await _db.Transactions.AsNoTracking()
            .Where(t => t.RequiresAttention)
            .OrderBy(t => t.UpdatedAt)
            .Take(MaxListSize)
            .ToListAsync(cancellationToken);
        return transactions.Select(t => TransactionMapping.ToDto(t)).ToList();
    }
}
