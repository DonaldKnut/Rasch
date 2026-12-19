using Rasch.Transactions.Contracts;
using Rasch.Transactions.Domain;
using Shouldly;

namespace Rasch.UnitTests.Transactions;

public sealed class TransactionLifecycleTests
{
    [Theory]
    [InlineData(TransactionStatus.Created, TransactionStatus.Submitted, true)]
    [InlineData(TransactionStatus.Created, TransactionStatus.Processing, true)]
    [InlineData(TransactionStatus.Created, TransactionStatus.Failed, true)]
    [InlineData(TransactionStatus.Created, TransactionStatus.Succeeded, false)]
    [InlineData(TransactionStatus.Submitted, TransactionStatus.Processing, true)]
    [InlineData(TransactionStatus.Submitted, TransactionStatus.Created, false)]
    [InlineData(TransactionStatus.Processing, TransactionStatus.Succeeded, true)]
    [InlineData(TransactionStatus.Processing, TransactionStatus.Failed, true)]
    [InlineData(TransactionStatus.Processing, TransactionStatus.Unknown, true)]
    [InlineData(TransactionStatus.Processing, TransactionStatus.Submitted, false)]
    [InlineData(TransactionStatus.Unknown, TransactionStatus.Succeeded, true)]
    [InlineData(TransactionStatus.Unknown, TransactionStatus.Failed, true)]
    [InlineData(TransactionStatus.Unknown, TransactionStatus.Processing, false)]
    [InlineData(TransactionStatus.Succeeded, TransactionStatus.Settled, true)]
    [InlineData(TransactionStatus.Succeeded, TransactionStatus.Failed, false)]
    [InlineData(TransactionStatus.Failed, TransactionStatus.Succeeded, false)]
    [InlineData(TransactionStatus.Settled, TransactionStatus.Refunded, true)]
    [InlineData(TransactionStatus.Settled, TransactionStatus.Succeeded, false)]
    public void CanTransition_OnlyAllowsDocumentedMoves(TransactionStatus from, TransactionStatus to, bool allowed) =>
        TransactionLifecycle.CanTransition(from, to).ShouldBe(allowed);

    [Theory]
    [InlineData(TransactionStatus.Created, false)]
    [InlineData(TransactionStatus.Submitted, false)]
    [InlineData(TransactionStatus.Processing, false)]
    [InlineData(TransactionStatus.Unknown, false)]
    [InlineData(TransactionStatus.Succeeded, true)]
    [InlineData(TransactionStatus.Failed, true)]
    [InlineData(TransactionStatus.Settled, true)]
    [InlineData(TransactionStatus.Refunded, true)]
    [InlineData(TransactionStatus.Reversed, true)]
    public void IsOutcomeFinal_MatchesEngineExpectations(TransactionStatus status, bool final) =>
        TransactionLifecycle.IsOutcomeFinal(status).ShouldBe(final);
}
