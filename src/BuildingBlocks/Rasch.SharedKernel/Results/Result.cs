namespace Rasch.SharedKernel.Results;

/// <summary>
/// Outcome of an operation that can fail for an expected business reason.
/// Unexpected faults and broken invariants are still exceptions.
/// </summary>
public class Result
{
    protected Result(bool isSuccess, Error? error)
    {
        if (isSuccess == (error is not null))
        {
            throw new ArgumentException("A successful result cannot carry an error, and a failed result must carry one.", nameof(error));
        }

        IsSuccess = isSuccess;
        Error = error;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    public Error? Error { get; }

    public static Result Success() => new(true, null);

    public static Result Failure(Error error) => new(false, error);

    public static Result<TValue> Success<TValue>(TValue value) => Result<TValue>.CreateSuccess(value);

    public static Result<TValue> Failure<TValue>(Error error) => Result<TValue>.CreateFailure(error);
}

public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    private Result(TValue? value, bool isSuccess, Error? error)
        : base(isSuccess, error)
    {
        _value = value;
    }

    public TValue Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("Cannot access the value of a failed result.");

    public static implicit operator Result<TValue>(TValue value) => CreateSuccess(value);

    internal static Result<TValue> CreateSuccess(TValue value) => new(value, true, null);

    internal static Result<TValue> CreateFailure(Error error) => new(default, false, error);
}
