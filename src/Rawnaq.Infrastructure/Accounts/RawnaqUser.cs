using Microsoft.AspNetCore.Identity;

namespace Rawnaq.Infrastructure.Accounts;

public enum UserKind
{
    Merchant = 1,
    Staff = 2
}

public sealed class RawnaqUser : IdentityUser<long>
{
    public UserKind Kind { get; init; }
    public string DisplayName { get; set; } = "";
    public string Locale { get; set; } = "en";
    public string Theme { get; set; } = "system";
    public DateTime? OnboardingCompletedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}
