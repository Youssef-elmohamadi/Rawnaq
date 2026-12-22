using Rawnaq.Application.Projects;

namespace Rawnaq.Infrastructure.Projects;

internal enum UploadState { Pending, Available, Removed, Cleaning }

internal sealed class CatalogUpload
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public long ProjectId { get; set; }
    public Guid Operation { get; set; }
    public string Name { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public UploadKind Kind { get; set; }
    public UploadState State { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public long Bytes { get; set; }
    public string? Digest { get; set; }
    public int? Sheet { get; set; }
    public Guid? MappingVersion { get; set; }
    public string? MappingJson { get; set; }
}

internal sealed class CatalogProduct
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public long ProjectId { get; set; }
    public long? UploadId { get; set; }
    public Guid? MappingVersion { get; set; }
    public long? SourceRow { get; set; }
    public string? OriginalJson { get; set; }
    public string ValuesJson { get; set; } = "{}";
    public string? Name { get; set; }
    public string? Sku { get; set; }
    public string? Category { get; set; }
    public string? Issues { get; set; }
    public bool Removed { get; set; }
}

internal sealed class CatalogImage
{
    public long Id { get; set; }
    public long AccountId { get; set; }
    public long ProjectId { get; set; }
    public long UploadId { get; set; }
    public long? ProductId { get; set; }
    public string Name { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public string MediaType { get; set; } = "";
    public string Digest { get; set; } = "";
    public int Order { get; set; }
    public MatchState Match { get; set; }
    public bool Removed { get; set; }
}

internal sealed class CatalogMatchKey
{
    public long AccountId { get; set; }
    public long ProjectId { get; set; }
    public long ProductId { get; set; }
    public string Digest { get; set; } = "";
}
