using Microsoft.EntityFrameworkCore;
using Rawnaq.Domain.Billing;
using Rawnaq.Infrastructure.Persistence;

namespace Rawnaq.Infrastructure.Billing;

internal static class WorkspaceBalances
{
    internal static async Task<Dictionary<long, long>> ReadAsync(RawnaqDbContext database, long[] authorized, CancellationToken token) =>
        authorized.Length == 0 ? [] : await database.Set<CreditWallet>().AsNoTracking().Where(wallet => authorized.Contains(wallet.AccountId))
            .ToDictionaryAsync(wallet => wallet.AccountId, wallet => wallet.Available, token);
}
