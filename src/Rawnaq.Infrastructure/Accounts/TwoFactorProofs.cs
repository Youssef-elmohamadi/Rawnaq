using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Accounts;

internal sealed class TwoFactorProofs(RawnaqDbContext database, UserManager<RawnaqUser> users)
{
    // Identity's authenticator provider validates against the real UTC clock.
    private static readonly TimeSpan ReplayWindow = TimeSpan.FromMinutes(5);

    public async Task LockUserAsync(long userId, CancellationToken cancellationToken) =>
        _ = await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM AspNetUsers WHERE Id={userId} FOR UPDATE", cancellationToken);

    // Call inside a transaction after locking the identity row.
    public async Task<bool> ConsumeAuthenticatorAsync(RawnaqUser user, string code, CancellationToken cancellationToken)
    {
        if (code is not { Length: 6 } || !code.All(char.IsAsciiDigit) ||
            !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code))
            return false;
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
            return false;

        var digest = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.ASCII.GetBytes(code)));
        var now = DateTime.UtcNow;
        var cutoff = now - ReplayWindow;
        if (await database.TwoFactorProofs.AnyAsync(row => row.UserId == user.Id &&
            row.Digest == digest && row.AcceptedAtUtc >= cutoff, cancellationToken))
            return false;
        await database.TwoFactorProofs.Where(row => row.UserId == user.Id && row.AcceptedAtUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        database.TwoFactorProofs.Add(new TwoFactorProof { UserId = user.Id, Digest = digest, AcceptedAtUtc = now });
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }

    public static string Digest(string code) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(code)));
}
