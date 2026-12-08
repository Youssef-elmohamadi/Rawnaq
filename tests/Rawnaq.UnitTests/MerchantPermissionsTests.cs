using Rawnaq.Application.Accounts;
using Rawnaq.Domain.Accounts;

namespace Rawnaq.UnitTests;

public sealed class MerchantPermissionsTests
{
    [Theory]
    [InlineData(MerchantRole.Owner, true, true, true, true, true)]
    [InlineData(MerchantRole.Manager, true, true, true, true, false)]
    [InlineData(MerchantRole.Editor, true, false, false, false, false)]
    [InlineData(MerchantRole.Reviewer, false, true, false, false, false)]
    [InlineData(MerchantRole.Viewer, false, false, false, false, false)]
    public void RoleHasOnlyApprovedDefaultPermissions(MerchantRole role, bool edit, bool review, bool export,
        bool consume, bool purchase)
    {
        Assert.True(MerchantPermissions.Allows(role, MerchantPermission.View, false, false));
        Assert.Equal(edit, MerchantPermissions.Allows(role, MerchantPermission.Edit, false, false));
        Assert.Equal(review, MerchantPermissions.Allows(role, MerchantPermission.Review, false, false));
        Assert.Equal(export, MerchantPermissions.Allows(role, MerchantPermission.Export, false, false));
        Assert.Equal(consume, MerchantPermissions.Allows(role, MerchantPermission.Consume, false, false));
        Assert.Equal(purchase, MerchantPermissions.Allows(role, MerchantPermission.Purchase, false, false));
        Assert.False(MerchantPermissions.CanManage(role, MerchantRole.Owner));
    }

    [Fact]
    public void PurchasesAndConsumptionAreIndependentAndCannotExpandRoleLimits()
    {
        Assert.True(MerchantPermissions.Allows(MerchantRole.Manager, MerchantPermission.Purchase, true, false));
        Assert.False(MerchantPermissions.Allows(MerchantRole.Manager, MerchantPermission.Purchase, false, true));
        Assert.True(MerchantPermissions.Allows(MerchantRole.Editor, MerchantPermission.Consume, false, true));
        Assert.False(MerchantPermissions.Allows(MerchantRole.Editor, MerchantPermission.Purchase, true, true));
        Assert.False(MerchantPermissions.Allows(MerchantRole.Reviewer, MerchantPermission.Consume, true, true));
        Assert.False(MerchantPermissions.CanManage(MerchantRole.Manager, MerchantRole.Manager));
        Assert.True(MerchantPermissions.CanManage(MerchantRole.Manager, MerchantRole.Editor));
    }
}
