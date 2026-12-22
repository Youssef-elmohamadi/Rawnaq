namespace Rawnaq.Domain.Stores;

public enum StorePlatform { Salla = 1, Zid, Shopify, Other }
public enum ContentLanguage { Arabic = 1, English, Both }
public enum WritingTone { Professional = 1, Friendly, Luxury, Casual, Persuasive, Custom }

public sealed record StoreProfile(string? PrimaryColor, string? SecondaryColor, string? Audience,
    ContentLanguage? Language, WritingTone? Tone, string? Instructions);

public sealed class Store
{
    private Store() { }

    public Store(long accountId, Guid creationKey, string name, DateTime now)
    {
        AccountId = accountId;
        CreationKey = creationKey;
        Name = name;
        CreatedAtUtc = UpdatedAtUtc = now;
    }

    public long Id { get; private set; }
    public long AccountId { get; private set; }
    public Guid CreationKey { get; private set; }
    public Guid Version { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = "";
    public string? Website { get; private set; }
    public StorePlatform? Platform { get; private set; }
    public string? Category { get; private set; }
    public string? Description { get; private set; }
    public string? LogoKey { get; private set; }
    public StoreProfile Profile { get; private set; } = new(null, null, null, null, null, null);
    public bool Archived { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public void SetIdentity(string name, string? website, StorePlatform? platform, string? category, string? description)
    {
        Name = name;
        Website = website;
        Platform = platform;
        Category = category;
        Description = description;
    }

    public void SetProfile(StoreProfile profile, string? logoKey) => (Profile, LogoKey) = (profile, logoKey);

    public void SetArchived(bool archived) => Archived = archived;

    public void Touch(DateTime now)
    {
        Version = Guid.NewGuid();
        UpdatedAtUtc = now;
    }
}
