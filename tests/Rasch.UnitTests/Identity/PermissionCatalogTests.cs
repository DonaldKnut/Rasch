using Rasch.Identity.Contracts;
using Shouldly;

namespace Rasch.UnitTests.Identity;

public sealed class PermissionCatalogTests
{
    [Fact]
    public void Owner_HoldsEveryBusinessPermission()
    {
        IReadOnlySet<string> owner = MerchantRoles.PermissionsOf(MerchantRoles.Owner);
        foreach (string role in MerchantRoles.All)
        {
            MerchantRoles.PermissionsOf(role).ShouldBeSubsetOf(owner);
        }
    }

    [Fact]
    public void Viewer_IsReadOnly()
    {
        IReadOnlySet<string> viewer = MerchantRoles.PermissionsOf(MerchantRoles.Viewer);
        viewer.ShouldAllBe(p => p.EndsWith(".read", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyOwnersAndAdminsManageMembers()
    {
        MerchantRoles.All
            .Where(role => MerchantRoles.PermissionsOf(role).Contains(Permissions.MembersManage))
            .ShouldBe([MerchantRoles.Owner, MerchantRoles.Admin], ignoreOrder: true);
    }

    [Fact]
    public void UnknownOrMissingRoles_HaveNoPermissions()
    {
        MerchantRoles.PermissionsOf(null).ShouldBeEmpty();
        MerchantRoles.PermissionsOf("superuser").ShouldBeEmpty();
        PlatformRoles.PermissionsOf(null).ShouldBeEmpty();
        PlatformRoles.PermissionsOf("owner").ShouldBeEmpty();
    }

    [Fact]
    public void ApiKeys_CannotBeGrantedTeamOrCredentialManagement()
    {
        Permissions.ApiKeyGrantable.ShouldNotContain(Permissions.MembersManage);
        Permissions.ApiKeyGrantable.ShouldNotContain(Permissions.ApiKeysManage);
        Permissions.ApiKeyGrantable.ShouldNotContain(Permissions.KybManage);
        Permissions.ApiKeyGrantable.ShouldNotContain(Permissions.BusinessManage);
        Permissions.ApiKeyGrantable.ShouldAllBe(p => !p.StartsWith("platform.", StringComparison.Ordinal));
    }

    [Fact]
    public void KybReview_BelongsOnlyToComplianceOfficers()
    {
        PlatformRoles.PermissionsOf(PlatformRoles.ComplianceOfficer).ShouldContain(Permissions.PlatformKybReview);
        PlatformRoles.PermissionsOf(PlatformRoles.PlatformAdmin).ShouldNotContain(Permissions.PlatformKybReview);
    }
}
