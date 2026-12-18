using Rasch.Merchants.Contracts;
using Rasch.SharedKernel.Domain;
using Rasch.SharedKernel.Monetary;

namespace Rasch.Merchants.Domain;

/// <summary>Countries where a business can be onboarded, and the currency its ledger accounts are opened in.</summary>
internal static class SupportedCountries
{
    private static readonly Dictionary<string, Currency> SettlementCurrencies = new(StringComparer.Ordinal)
    {
        ["NG"] = Currency.NGN,
        ["GH"] = Currency.GHS,
        ["KE"] = Currency.KES,
    };

    public static IReadOnlyCollection<string> Codes => SettlementCurrencies.Keys;

    public static bool TryGetSettlementCurrency(string? countryCode, out Currency currency)
    {
        if (countryCode is not null && SettlementCurrencies.TryGetValue(countryCode, out Currency? found))
        {
            currency = found;
            return true;
        }

        currency = Currency.NGN;
        return false;
    }
}

internal sealed class Business : AggregateRoot<Guid>
{
    public const int MaxNameLength = 200;

    private Business()
        : base(Guid.Empty)
    {
        LegalName = string.Empty;
        CountryCode = string.Empty;
    }

    public string LegalName { get; private set; }

    public string? TradingName { get; private set; }

    public BusinessType Type { get; private set; }

    /// <summary>ISO 3166-1 alpha-2 country of incorporation.</summary>
    public string CountryCode { get; private set; }

    public BusinessStatus Status { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public Currency SettlementCurrency =>
        SupportedCountries.TryGetSettlementCurrency(CountryCode, out Currency currency)
            ? currency
            : throw new InvalidOperationException($"Business {Id} has unsupported country {CountryCode}.");

    public static Business Create(string legalName, string? tradingName, BusinessType type, string countryCode, Guid createdBy, DateTimeOffset now)
    {
        var business = new Business
        {
            Id = Guid.CreateVersion7(now),
            LegalName = legalName,
            TradingName = tradingName,
            Type = type,
            CountryCode = countryCode,
            Status = BusinessStatus.Onboarding,
            CreatedByUserId = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };
        business.Raise(new BusinessCreated(business.Id, createdBy, now));
        return business;
    }

    public void Activate(DateTimeOffset now)
    {
        if (Status == BusinessStatus.Active)
        {
            return;
        }

        Status = BusinessStatus.Active;
        ActivatedAt ??= now;
        UpdatedAt = now;
        Raise(new BusinessActivated(Id, now));
    }
}

internal sealed class Membership : Entity<Guid>
{
    private Membership()
        : base(Guid.Empty)
    {
        Role = string.Empty;
    }

    public Guid BusinessId { get; private set; }

    public Guid UserId { get; private set; }

    public string Role { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Membership Create(Guid businessId, Guid userId, string role, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        BusinessId = businessId,
        UserId = userId,
        Role = role,
        CreatedAt = now,
        UpdatedAt = now,
    };

    public void ChangeRole(string role, DateTimeOffset now)
    {
        Role = role;
        UpdatedAt = now;
    }
}

/// <summary>An emailed invitation to join a business. The token is stored only as a hash and can be used once.</summary>
internal sealed class Invitation : Entity<Guid>
{
    private Invitation()
        : base(Guid.Empty)
    {
        Email = string.Empty;
        Role = string.Empty;
        TokenHash = string.Empty;
    }

    public Guid BusinessId { get; private set; }

    public string Email { get; private set; }

    public string Role { get; private set; }

    public string TokenHash { get; private set; }

    public Guid InvitedByUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public Guid? AcceptedByUserId { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public static Invitation Issue(Guid businessId, string email, string role, string tokenHash, Guid invitedBy, DateTimeOffset now, TimeSpan lifetime) => new()
    {
        Id = Guid.CreateVersion7(now),
        BusinessId = businessId,
        Email = email,
        Role = role,
        TokenHash = tokenHash,
        InvitedByUserId = invitedBy,
        CreatedAt = now,
        ExpiresAt = now.Add(lifetime),
    };

    public bool IsPendingAt(DateTimeOffset now) => AcceptedAt is null && RevokedAt is null && now < ExpiresAt;

    public void Accept(Guid userId, DateTimeOffset now)
    {
        AcceptedAt = now;
        AcceptedByUserId = userId;
    }

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
