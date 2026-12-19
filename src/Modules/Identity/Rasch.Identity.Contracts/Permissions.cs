using System.Collections.Frozen;

namespace Rasch.Identity.Contracts;

/// <summary>
/// Every authorization decision is made against a permission, never a role name. Permission strings are stable
/// identifiers stored on API keys; never rename a published value.
/// </summary>
public static class Permissions
{
    // Business-scoped (merchant team members and API keys)
    public const string BusinessRead = "business.read";
    public const string BusinessManage = "business.manage";
    public const string MembersRead = "members.read";
    public const string MembersManage = "members.manage";
    public const string KybManage = "kyb.manage";
    public const string ApiKeysManage = "api_keys.manage";
    public const string BalancesRead = "balances.read";
    public const string PaymentsRead = "payments.read";
    public const string PaymentsWrite = "payments.write";
    public const string PayoutsWrite = "payouts.write";

    // Platform staff
    public const string PlatformKybReview = "platform.kyb.review";
    public const string PlatformUsersManage = "platform.users.manage";
    public const string PlatformAuditRead = "platform.audit.read";
    public const string PlatformTransactionsRead = "platform.transactions.read";
    public const string PlatformPricingManage = "platform.pricing.manage";

    /// <summary>Permissions an API key may carry. Team, KYB and key management stay interactive-only.</summary>
    public static readonly FrozenSet<string> ApiKeyGrantable = new[]
    {
        BusinessRead, BalancesRead, PaymentsRead, PaymentsWrite, PayoutsWrite,
    }.ToFrozenSet(StringComparer.Ordinal);
}

/// <summary>Roles a user can hold within one business.</summary>
public static class MerchantRoles
{
    public const string Owner = "owner";
    public const string Admin = "admin";
    public const string Developer = "developer";
    public const string Finance = "finance";
    public const string Viewer = "viewer";

    private static readonly FrozenDictionary<string, FrozenSet<string>> RolePermissions = new Dictionary<string, FrozenSet<string>>
    {
        [Owner] = Set(
            Permissions.BusinessRead, Permissions.BusinessManage, Permissions.MembersRead, Permissions.MembersManage,
            Permissions.KybManage, Permissions.ApiKeysManage, Permissions.BalancesRead, Permissions.PaymentsRead,
            Permissions.PaymentsWrite, Permissions.PayoutsWrite),
        [Admin] = Set(
            Permissions.BusinessRead, Permissions.BusinessManage, Permissions.MembersRead, Permissions.MembersManage,
            Permissions.KybManage, Permissions.ApiKeysManage, Permissions.BalancesRead, Permissions.PaymentsRead,
            Permissions.PaymentsWrite),
        [Developer] = Set(
            Permissions.BusinessRead, Permissions.MembersRead, Permissions.ApiKeysManage, Permissions.PaymentsRead,
            Permissions.PaymentsWrite),
        [Finance] = Set(
            Permissions.BusinessRead, Permissions.MembersRead, Permissions.BalancesRead, Permissions.PaymentsRead,
            Permissions.PayoutsWrite),
        [Viewer] = Set(Permissions.BusinessRead, Permissions.BalancesRead, Permissions.PaymentsRead),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IReadOnlyCollection<string> All => RolePermissions.Keys;

    public static bool IsDefined(string? role) => role is not null && RolePermissions.ContainsKey(role);

    public static IReadOnlySet<string> PermissionsOf(string? role) =>
        role is not null && RolePermissions.TryGetValue(role, out FrozenSet<string>? permissions) ? permissions : FrozenSet<string>.Empty;

    private static FrozenSet<string> Set(params string[] permissions) => permissions.ToFrozenSet(StringComparer.Ordinal);
}

/// <summary>Roles held by Rasch staff, independent of any business.</summary>
public static class PlatformRoles
{
    public const string PlatformAdmin = "platform_admin";
    public const string ComplianceOfficer = "compliance_officer";

    private static readonly FrozenDictionary<string, FrozenSet<string>> RolePermissions = new Dictionary<string, FrozenSet<string>>
    {
        [PlatformAdmin] = new[]
        {
            Permissions.PlatformUsersManage, Permissions.PlatformAuditRead, Permissions.PlatformTransactionsRead, Permissions.PlatformPricingManage,
        }.ToFrozenSet(StringComparer.Ordinal),
        [ComplianceOfficer] = new[]
        {
            Permissions.PlatformKybReview, Permissions.PlatformAuditRead, Permissions.PlatformTransactionsRead,
        }.ToFrozenSet(StringComparer.Ordinal),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool IsDefined(string? role) => role is not null && RolePermissions.ContainsKey(role);

    public static IReadOnlySet<string> PermissionsOf(string? role) =>
        role is not null && RolePermissions.TryGetValue(role, out FrozenSet<string>? permissions) ? permissions : FrozenSet<string>.Empty;
}
