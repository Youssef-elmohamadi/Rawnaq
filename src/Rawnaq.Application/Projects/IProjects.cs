using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;

namespace Rawnaq.Application.Projects;

public enum ProjectSort { Updated, Created, Name }
public enum CatalogFilter { All, Incomplete, Invalid, WithoutImages }
public enum UploadKind { Catalog, Image, Archive }
public enum MatchState { Unmatched, Automatic, Conflict, Manual }
public enum ProductField
{
    Ignore, Sku, Name, Identifier, Description, Category, Brand, Price, DiscountedPrice, Stock, Weight, Dimensions,
    ProductUrl, ImageReferences, Attributes
}

public sealed record ProjectAccess(bool Edit, bool ManageStores);
public sealed record ProjectStore(long Id, string Name);
public sealed record ProjectQuery(string? Search, ProjectStatus? Status, long? Store, ProjectSort Sort, int Page,
    DateOnly? CreatedFrom = null, DateOnly? CreatedThrough = null);
public sealed record ProjectRow(long Id, long StoreId, string Store, string Name, ProjectStatus Status, ProjectStep Step,
    int Products, int Images, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);
public sealed record ProjectPage(ProjectAccess Access, IReadOnlyList<ProjectRow> Items, int Page, int Pages, int Total)
{
    public bool HasActiveStore { get; init; }
}
public sealed record ProjectView(ProjectAccess Access, ProjectRow Row, string? Description, string Creator, Guid Version,
    Enhancement Enhancements, StoreProfile Brand, StoreProfile Overrides, DateTime? ConfirmedAtUtc);
public sealed record ProjectInput(long StoreId, string? Name, string? Description);
public sealed record ProjectResult(string? Error = null, long? Id = null, string? Field = null);
public sealed record IntakeUpload(long Id, string Name, UploadKind Kind, bool Mapped, long Bytes);
public sealed record SheetPreview(IReadOnlyList<string> Sheets, int Sheet, IReadOnlyList<string> Headers,
    IReadOnlyList<string[]> Samples, IReadOnlyDictionary<int, ProductField> Mapping);
public sealed record IntakeFile(Stream Stream, string MediaType, string Name);
public sealed record IntakeSummary(int Products, int Images, int MatchedProducts, int AttentionProducts,
    int UnmatchedImages, int InvalidProducts, int Conflicts, int AutomaticImages, int ManualImages);
public sealed record ProductRow(long Id, string? Sku, string? Name, string? Category, int Images, long? Primary,
    string? Issues, long? SourceRow);
public sealed record ReviewPage(IReadOnlyList<ProductRow> Items, IntakeSummary Summary, int Page, int Pages, int Total);
public sealed record ProductView(long Id, IReadOnlyDictionary<ProductField, string> Values,
    IReadOnlyList<string>? Original, long? SourceRow, string? Issues, IReadOnlyList<ProjectImage> Images);
public sealed record ProjectImage(long Id, string Name, long? ProductId, string? ProductName, MatchState Match, int Order);
public sealed record ImagePage(IReadOnlyList<ProjectImage> Items, int Page, int Pages)
{
    public string? ProductName { get; init; }
}
public sealed record IntakePolicy(long CatalogBytes, long ImageBytes, long ArchiveBytes);

public interface IProjects
{
    Task<ProjectAccess?> AccessAsync(long workspace, CancellationToken token);
    Task<IReadOnlyList<ProjectStore>> StoresAsync(long workspace, string? search, long? selected, CancellationToken token, bool activeOnly = true);
    Task<ProjectPage?> ListAsync(long workspace, ProjectQuery query, CancellationToken token);
    Task<ProjectView?> ReadAsync(long workspace, long project, CancellationToken token);
    Task<ProjectResult> SaveAsync(long workspace, long? project, Guid version, ProjectInput input, CancellationToken token);
    Task<ProjectResult> PreferencesAsync(long workspace, long project, Guid version, Enhancement enhancements, StoreProfile profile, CancellationToken token);
    Task<ProjectResult> ArchiveAsync(long workspace, long project, Guid version, bool archive, CancellationToken token);
    IntakePolicy Policy { get; }
    Task<IReadOnlyList<IntakeUpload>> UploadsAsync(long workspace, long project, CancellationToken token);
    Task<ProjectResult> UploadAsync(long workspace, long project, Guid operation, string name, Stream source, long? replacement, CancellationToken token);
    Task<ProjectResult> RemoveUploadAsync(long workspace, long project, long upload, Guid version, CancellationToken token);
    Task<SheetPreview?> PreviewAsync(long workspace, long project, long upload, int? sheet, CancellationToken token);
    Task<ProjectResult> MapAsync(long workspace, long project, long upload, Guid version, int sheet, IReadOnlyDictionary<int, ProductField> mapping, CancellationToken token);
    Task<ProjectResult> ConfirmAsync(long workspace, long project, Guid version, CancellationToken token);
    Task<ReviewPage?> ReviewAsync(long workspace, long project, string? search, CatalogFilter filter, int page, CancellationToken token);
    Task<ProductView?> ProductAsync(long workspace, long project, long product, CancellationToken token);
    Task<ProjectResult> SaveProductAsync(long workspace, long project, long? product, Guid version, IReadOnlyDictionary<ProductField, string?> values, CancellationToken token);
    Task<ProjectResult> RemoveProductsAsync(long workspace, long project, Guid version, IReadOnlyList<long> products, CancellationToken token);
    Task<ImagePage?> ImagesAsync(long workspace, long project, MatchState? filter, long? product, int page, CancellationToken token);
    Task<IReadOnlyList<ProductRow>> ImageCandidatesAsync(long workspace, long project, long image, CancellationToken token);
    Task<ProjectResult> MatchAsync(long workspace, long project, Guid version, CancellationToken token);
    Task<ProjectResult> ChangeImageAsync(long workspace, long project, long image, Guid version, long? product, bool remove, bool primary, int order, CancellationToken token);
    Task<IntakeFile?> OpenImageAsync(long workspace, long project, long image, CancellationToken token);
    Task<IntakeFile?> OpenThumbnailAsync(long workspace, long project, long image, CancellationToken token);
    byte[] ExampleTemplate();
}
