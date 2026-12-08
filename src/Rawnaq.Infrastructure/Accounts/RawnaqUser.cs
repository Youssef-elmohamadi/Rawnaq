using Microsoft.AspNetCore.Identity;
using Rawnaq.Domain.Accounts;

namespace Rawnaq.Infrastructure.Accounts;

public enum UserKind
{
    Merchant = 1,
    Staff = 2
}

public sealed class RawnaqUser : IdentityUser<long>
{
    public UserKind Kind { get; init; }
    public long? AccountId { get; init; }
    public Account? Account { get; init; }
    public string DisplayName { get; set; } = "";
    public string Locale { get; set; } = "en";
    public string Theme { get; set; } = "system";
    public DateTime? OnboardingCompletedAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}
