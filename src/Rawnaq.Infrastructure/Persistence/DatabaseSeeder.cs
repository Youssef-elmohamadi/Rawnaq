using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rawnaq.Application.Accounts;
using Rawnaq.Infrastructure.Accounts;

namespace Rawnaq.Infrastructure.Persistence;

internal static class DatabaseSeeder
{
    internal static async Task SeedAsync(RawnaqDbContext database, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await database.PlatformAccessGuards.AnyAsync(guard => guard.Id == 1, cancellationToken))
            throw new InvalidOperationException("The platform bootstrap guard is missing.");

        var roles = await database.Roles.Where(role => role.NormalizedName != null)
            .ToDictionaryAsync(role => role.NormalizedName!, cancellationToken);
        foreach (var name in PlatformAccess.Roles)
        {
            var normalized = name.ToUpperInvariant();
            if (roles.ContainsKey(normalized))
                continue;

            var role = new IdentityRole<long>(name) { NormalizedName = normalized, ConcurrencyStamp = Guid.NewGuid().ToString() };
            database.Roles.Add(role);
            roles.Add(normalized, role);
        }

        var codes = (await database.PlatformPermissions.Select(permission => permission.Code)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        foreach (var permission in PlatformAccess.Permissions.Where(permission => !codes.Contains(permission.Code)))
            database.PlatformPermissions.Add(new PlatformPermissionRecord { Code = permission.Code });
        await database.SaveChangesAsync(cancellationToken);

        var grants = (await database.PlatformRolePermissions.AsNoTracking().ToListAsync(cancellationToken))
            .Select(grant => (grant.RoleId, grant.Code)).ToHashSet();
        foreach (var permission in PlatformAccess.Permissions)
        {
            var names = permission.DefaultRoles.Append(PlatformAccess.SuperAdmin).Distinct(StringComparer.Ordinal);
            foreach (var name in names)
            {
                var roleId = roles[name.ToUpperInvariant()].Id;
                if (grants.Add((roleId, permission.Code)))
                    database.PlatformRolePermissions.Add(new PlatformRolePermission { RoleId = roleId, Code = permission.Code });
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
