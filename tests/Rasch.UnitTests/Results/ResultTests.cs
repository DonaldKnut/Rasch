using Rasch.SharedKernel.Results;
using Shouldly;

namespace Rasch.UnitTests.Results;

public sealed class ResultTests
{
    [Fact]
    public void Success_CarriesValue()
    {
        Result<int> result = Result.Success(42);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Failure_CarriesErrorAndHidesValue()
    {
        Error error = Error.Validation("amount_invalid", "Amount must be positive.");

        Result<int> result = Result.Failure<int>(error);

        result.IsFailure.ShouldBeTrue();
        result.Error.ShouldBe(error);
        Should.Throw<InvalidOperationException>(() => result.Value);
    }
}
