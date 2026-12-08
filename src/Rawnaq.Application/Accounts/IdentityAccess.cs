namespace Rawnaq.Application.Accounts;

public static class IdentityAccess
{
    public const string StaffMfaPolicy = "StaffMfa";
    public const string AccountAttemptPolicy = "AccountAttempt";
    public const string RegistrationAttemptPolicy = "RegistrationAttempt";
    public const string LoginAttemptPolicy = "LoginAttempt";
    public const string TenantClaim = "rawnaq:tenant";
    public const string StaffMfaClaim = "rawnaq:staff-mfa";
}
