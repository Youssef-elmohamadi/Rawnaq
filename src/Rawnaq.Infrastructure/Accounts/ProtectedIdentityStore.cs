using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class ProtectedIdentityStore(RawnaqDbContext database, IdentityErrorDescriber errors,
    IDataProtectionProvider protection) : UserStore<RawnaqUser, IdentityRole<long>, RawnaqDbContext, long>(database, errors)
{
    internal const string Prefix = "protected:v1:";
    private readonly IDataProtector keys = protection.CreateProtector("Rawnaq.Identity.Authenticator.v1");

    public override Task SetAuthenticatorKeyAsync(RawnaqUser user, string key, CancellationToken cancellationToken = default) =>
        base.SetAuthenticatorKeyAsync(user, Prefix + Protector(user.Id).Protect(key), cancellationToken);

    public override async Task<string?> GetAuthenticatorKeyAsync(RawnaqUser user, CancellationToken cancellationToken = default)
    {
        var stored = await base.GetAuthenticatorKeyAsync(user, cancellationToken);
        if (stored is null || !stored.StartsWith(Prefix, StringComparison.Ordinal))
            return null; // Seal existing enrollments before serving traffic.
        try
        {
            return Protector(user.Id).Unprotect(stored[Prefix.Length..]);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    internal async Task SealExistingAsync(RawnaqUser user, CancellationToken cancellationToken)
    {
        var stored = await base.GetAuthenticatorKeyAsync(user, cancellationToken);
        if (!string.IsNullOrEmpty(stored) && !stored.StartsWith(Prefix, StringComparison.Ordinal))
            await SetAuthenticatorKeyAsync(user, stored, cancellationToken);
    }

    private IDataProtector Protector(long userId) =>
        keys.CreateProtector(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
