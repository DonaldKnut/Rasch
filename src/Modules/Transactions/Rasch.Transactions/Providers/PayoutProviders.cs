using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Rasch.Infrastructure.Context;
using Rasch.SharedKernel.Monetary;
using Rasch.Transactions.Contracts;

namespace Rasch.Transactions.Providers;

/// <param name="RequestReference">Our unique reference for this instruction; providers must treat it as an idempotency key.</param>
internal sealed record PayoutInstruction(
    string RequestReference,
    Money Amount,
    string BankCode,
    string AccountNumber,
    string? AccountName,
    string? Narration);

internal sealed record ProviderResult(ProviderOutcome Outcome, string? ProviderReference = null, string? ErrorCode = null, string? Message = null)
{
    public static ProviderResult Unknown(string errorCode, string message) => new(ProviderOutcome.Unknown, null, errorCode, message);
}

/// <summary>
/// A bank or switch that can send money. Implementations must return <see cref="ProviderOutcome.Failed"/> only when the
/// provider has definitively not moved the money; anything ambiguous is <see cref="ProviderOutcome.Unknown"/>.
/// Credentials come from configuration or a secret store, never from code.
/// </summary>
internal interface IPayoutProvider
{
    string Name { get; }

    /// <summary>Sandbox providers simulate outcomes and never move real money; they are refused in production.</summary>
    bool IsSandbox { get; }

    Task<ProviderResult> SubmitPayoutAsync(PayoutInstruction instruction, CancellationToken cancellationToken);

    /// <summary>Looks up the outcome of an earlier instruction, identified by its <see cref="PayoutInstruction.RequestReference"/>.</summary>
    Task<ProviderResult> InquireAsync(PayoutInstruction instruction, CancellationToken cancellationToken);
}

internal sealed class PayoutProviderRegistry
{
    private readonly Dictionary<string, IPayoutProvider> _providers;
    private readonly PlatformEnvironment _environment;

    public PayoutProviderRegistry(IEnumerable<IPayoutProvider> providers, IOptions<PlatformOptions> platform)
    {
        _providers = providers.ToDictionary(p => p.Name, StringComparer.Ordinal);
        _environment = platform.Value.Environment;
    }

    /// <summary>The provider if it is registered and allowed in this environment; sandbox providers are never usable in production.</summary>
    public IPayoutProvider? Find(string name) =>
        _providers.TryGetValue(name, out IPayoutProvider? provider) && (_environment == PlatformEnvironment.Sandbox || !provider.IsSandbox)
            ? provider
            : null;

    public bool IsSandboxProvider(string name) => _providers.TryGetValue(name, out IPayoutProvider? provider) && provider.IsSandbox;
}

/// <summary>
/// Simulated payouts, deterministic by the destination account number's last four digits so every recovery path can be
/// exercised end to end:
/// <list type="bullet">
/// <item><c>0000</c> rejected by the provider.</item>
/// <item><c>1111</c> submission times out; inquiry finds it succeeded.</item>
/// <item><c>2222</c> submission times out; inquiry finds it failed.</item>
/// <item><c>3333</c> accepted as pending; inquiry finds it succeeded.</item>
/// <item><c>4444</c> outcome never becomes known.</item>
/// <item><c>5555</c> the provider call throws; inquiry finds it succeeded.</item>
/// <item>anything else succeeds immediately.</item>
/// </list>
/// </summary>
internal sealed class SandboxPayoutProvider : IPayoutProvider
{
    public const string ProviderName = "sandbox";

    private readonly ConcurrentDictionary<string, int> _submissions = new(StringComparer.Ordinal);

    public string Name => ProviderName;

    public bool IsSandbox => true;

    public Task<ProviderResult> SubmitPayoutAsync(PayoutInstruction instruction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        _submissions.AddOrUpdate(instruction.RequestReference, 1, (_, count) => count + 1);
        string reference = ProviderReferenceFor(instruction);
        return Scenario(instruction) switch
        {
            "0000" => Task.FromResult(new ProviderResult(ProviderOutcome.Failed, reference, "account_invalid", "Destination account is invalid.")),
            "1111" or "2222" => Task.FromException<ProviderResult>(new TimeoutException("Simulated provider timeout.")),
            "3333" => Task.FromResult(new ProviderResult(ProviderOutcome.Pending, reference)),
            "4444" => Task.FromResult(ProviderResult.Unknown("provider_ambiguous", "Simulated ambiguous response.")),
            "5555" => Task.FromException<ProviderResult>(new HttpRequestException("Simulated connection reset.")),
            _ => Task.FromResult(new ProviderResult(ProviderOutcome.Succeeded, reference)),
        };
    }

    public Task<ProviderResult> InquireAsync(PayoutInstruction instruction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(instruction);

        string reference = ProviderReferenceFor(instruction);
        return Task.FromResult(Scenario(instruction) switch
        {
            "0000" => new ProviderResult(ProviderOutcome.Failed, reference, "account_invalid", "Destination account is invalid."),
            "2222" => new ProviderResult(ProviderOutcome.Failed, reference, "beneficiary_bank_unavailable", "Beneficiary bank unavailable."),
            "4444" => ProviderResult.Unknown("provider_ambiguous", "Status still unavailable."),
            _ => new ProviderResult(ProviderOutcome.Succeeded, reference),
        });
    }

    /// <summary>How many times an instruction was submitted (test and diagnostics aid; should always be 1).</summary>
    public int SubmissionCount(string requestReference) => _submissions.TryGetValue(requestReference, out int count) ? count : 0;

    private static string Scenario(PayoutInstruction instruction) =>
        instruction.AccountNumber.Length >= 4 ? instruction.AccountNumber[^4..] : instruction.AccountNumber;

    private static string ProviderReferenceFor(PayoutInstruction instruction) => $"sbx_{instruction.RequestReference}";
}
