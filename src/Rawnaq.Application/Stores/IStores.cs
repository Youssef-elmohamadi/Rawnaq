using Rawnaq.Domain.Stores;

namespace Rawnaq.Application.Stores;

public enum StoreStatus { Active, Archived, All }
public enum StoreSort { Updated, Name, Newest }
public enum StoreOutcome { Saved, Forbidden, Missing, Conflict, Invalid, StorageUnavailable }

public sealed record StoreQuery(string? Search, StorePlatform? Platform, StoreStatus Status, StoreSort Sort, int Page);
public sealed record StoreAccess(string Workspace, bool Manage, bool EditBrand);
public sealed record StoreSummary(long Id, string Name, string? Website, StorePlatform? Platform,
    string? Category, bool HasLogo, bool Archived, Guid Version);
public sealed record StoreDetails(StoreSummary Summary, string? Description, StoreProfile Profile, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
public sealed record StoreList(StoreAccess Access, IReadOnlyList<StoreSummary> Stores, int Page, int TotalPages);
public sealed record StoreView(StoreAccess Access, StoreDetails Store);
public sealed record StoreInput(string? Name, string? Website, StorePlatform? Platform,
    string? Category, string? Description, StoreProfile Profile);
public sealed record StoreWrite(StoreOutcome Outcome, long? Id = null, IReadOnlyDictionary<string, string>? Errors = null);

public interface IStores
{
    Task<StoreAccess?> AccessAsync(long workspace, CancellationToken cancellationToken);
    Task<StoreList?> ListAsync(long workspace, StoreQuery query, CancellationToken cancellationToken);
    Task<StoreView?> ReadAsync(long workspace, long store, CancellationToken cancellationToken);
    Task<Stream?> OpenLogoAsync(long workspace, long store, CancellationToken cancellationToken);
    Task<StoreWrite> SaveAsync(long workspace, long? store, Guid version, StoreInput input, Stream? logo,
        bool removeLogo, CancellationToken cancellationToken);
    Task<StoreWrite> ArchiveAsync(long workspace, long store, Guid version, bool archived, CancellationToken cancellationToken);
}
