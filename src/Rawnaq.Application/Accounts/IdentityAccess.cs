namespace Rawnaq.Application.Accounts;

public static class IdentityAccess
{
    public const string LocaleClaim = "rawnaq:locale";
    public const string ThemeClaim = "rawnaq:theme";
    public const string StaffMfaPolicy = "StaffMfa";
    public const string MerchantPolicy = "MerchantIdentity";
    public const string AccountAttemptPolicy = "AccountAttempt";
    public const string RegistrationAttemptPolicy = "RegistrationAttempt";
    public const string LoginAttemptPolicy = "LoginAttempt";
    public const string PasswordAttemptPolicy = "PasswordAttempt";
    public const string TenantClaim = "rawnaq:tenant";
    public const string MerchantClaim = "rawnaq:merchant";
    public const string ActiveMerchantClaim = "rawnaq:merchant-active";
    public const string ActiveMerchantPolicy = "ActiveMerchant";
    public const string IdentityHoldClaim = "rawnaq:deletion-hold";
    public const string StaffMfaClaim = "rawnaq:staff-mfa";
}
