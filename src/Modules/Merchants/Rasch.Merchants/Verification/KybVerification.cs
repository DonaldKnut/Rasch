using Rasch.Merchants.Domain;

namespace Rasch.Merchants.Verification;

internal sealed record KybVerificationSubject(
    Guid BusinessId,
    string LegalName,
    string CountryCode,
    string RegistrationNumber,
    string TaxId);

internal sealed record KybCheckResult(string CheckType, KybCheckOutcome Outcome, string? ProviderReference, string Summary);

/// <summary>
/// Automated registry and tax checks (e.g. a corporate registry or tax authority lookup through a licensed data
/// provider). Results are evidence for a human reviewer; a provider never approves a business on its own.
/// </summary>
internal interface IKybVerificationProvider
{
    string Name { get; }

    Task<IReadOnlyList<KybCheckResult>> RunChecksAsync(KybVerificationSubject subject, CancellationToken cancellationToken);
}

/// <summary>
/// Deterministic sandbox provider with no external calls. Registration numbers ending in <c>0000</c> fail the
/// registry check and tax IDs ending in <c>0000</c> fail the tax check, so tests can exercise rejection paths.
/// </summary>
internal sealed class SandboxKybVerificationProvider : IKybVerificationProvider
{
    public string Name => "sandbox";

    public Task<IReadOnlyList<KybCheckResult>> RunChecksAsync(KybVerificationSubject subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);

        IReadOnlyList<KybCheckResult> results =
        [
            subject.RegistrationNumber.EndsWith("0000", StringComparison.Ordinal)
                ? new KybCheckResult("company_registry", KybCheckOutcome.Failed, null, "Sandbox: registration number not found.")
                : new KybCheckResult("company_registry", KybCheckOutcome.Passed, $"sbx_reg_{subject.BusinessId:N}", "Sandbox: registration number matched."),
            subject.TaxId.EndsWith("0000", StringComparison.Ordinal)
                ? new KybCheckResult("tax_id", KybCheckOutcome.Failed, null, "Sandbox: tax ID not found.")
                : new KybCheckResult("tax_id", KybCheckOutcome.Passed, $"sbx_tax_{subject.BusinessId:N}", "Sandbox: tax ID matched."),
        ];
        return Task.FromResult(results);
    }
}
