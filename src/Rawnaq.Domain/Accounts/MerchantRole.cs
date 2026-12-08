namespace Rawnaq.Domain.Accounts;

public enum MerchantRole
{
    Owner = 1,
    Manager = 2,
    Editor = 3,
    Reviewer = 4,
    Viewer = 5
}

public enum MerchantMembershipStatus
{
    Active = 1,
    Left = 2,
    Removed = 3
}
