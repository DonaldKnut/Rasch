namespace Rasch.SharedKernel.Monetary;

public sealed class CurrencyMismatchException : InvalidOperationException
{
    public CurrencyMismatchException(Currency expected, Currency actual)
        : base($"Currency mismatch: cannot combine {expected.Code} with {actual.Code}.")
    {
        Expected = expected;
        Actual = actual;
    }

    public Currency Expected { get; }

    public Currency Actual { get; }
}

public sealed class UnsupportedCurrencyException : ArgumentException
{
    public UnsupportedCurrencyException(string? code)
        : base($"Currency '{code}' is not supported.")
    {
        Code = code;
    }

    public string? Code { get; }
}
