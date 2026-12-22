using Rawnaq.Domain.Stores;

namespace Rawnaq.Domain.Projects;

public enum ProjectStatus
{
    Draft, Importing, MappingRequired, ReadyForProcessing, Queued, Processing, AwaitingReview, Completed, Failed, Archived
}

[Flags]
public enum Enhancement
{
    None = 0, RemoveBackground = 1, ImproveLighting = 2, ResizeImages = 4, GenerateBackground = 8,
    OverlayDimensions = 16, ImproveTitle = 32, ShortDescription = 64, DetailedDescription = 128, Seo = 256,
    GenerateContent = 512
}

public enum ProjectStep { Information = 1, Preferences, Upload, Mapping, Review }

public sealed class Project
{
    private Project() { }

    public Project(long accountId, long storeId, long createdBy, Guid creationKey, string name, string? description,
        StoreProfile brand, DateTime now)
    {
        AccountId = accountId;
        StoreId = storeId;
        CreatedBy = createdBy;
        CreationKey = creationKey;
        CreatedAtUtc = now;
        Brand = brand;
        Edit(name, description);
        Touch(now);
    }

    public long Id { get; private set; }
    public long AccountId { get; private set; }
    public long StoreId { get; private set; }
    public long CreatedBy { get; private set; }
    public Guid CreationKey { get; private set; }
    public Guid Version { get; private set; }
    public string Name { get; private set; } = "";
    public string? Description { get; private set; }
    public StoreProfile Brand { get; private set; } = new(null, null, null, null, null, null);
    public StoreProfile Overrides { get; private set; } = new(null, null, null, null, null, null);
    public Enhancement Enhancements { get; private set; }
    public ProjectStatus Status { get; private set; }
    public ProjectStatus? ArchivedFrom { get; private set; }
    public ProjectStep Step { get; private set; } = ProjectStep.Preferences;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }

    public bool CanEdit => IsEditable(Status);

    public static bool IsEditable(ProjectStatus status) => status is
        ProjectStatus.Draft or ProjectStatus.Importing or ProjectStatus.MappingRequired or ProjectStatus.ReadyForProcessing;

    public void Edit(string name, string? description) => (Name, Description) = (name, description);

    public void SetPreferences(Enhancement enhancements, StoreProfile profile)
    {
        Enhancements = enhancements;
        Overrides = profile;
        if (Step < ProjectStep.Upload) Step = ProjectStep.Upload;
    }

    public void UpdateIntake(ProjectStep step, bool pendingMapping)
    {
        Status = pendingMapping ? ProjectStatus.MappingRequired : step == ProjectStep.Upload ? ProjectStatus.Draft : ProjectStatus.Importing;
        Step = step;
        ConfirmedAtUtc = null;
    }

    public void Confirm(DateTime now)
    {
        Status = ProjectStatus.ReadyForProcessing;
        Step = ProjectStep.Review;
        ConfirmedAtUtc = now;
    }

    public void SetArchived(bool archive)
    {
        if (archive && CanEdit)
        {
            ArchivedFrom = Status;
            Status = ProjectStatus.Archived;
        }
        if (!archive && Status == ProjectStatus.Archived && ArchivedFrom is { } previous)
        {
            Status = previous;
            ArchivedFrom = null;
        }
    }

    public void Touch(DateTime now) => (Version, UpdatedAtUtc) = (Guid.NewGuid(), now);

    public void QueueProcessing(DateTime now)
    {
        if (Status != ProjectStatus.ReadyForProcessing) throw new InvalidOperationException("Project must be ready.");
        Status = ProjectStatus.Queued;
        UpdatedAtUtc = now;
    }

    public void RunProcessing(DateTime now)
    {
        if (Status == ProjectStatus.Queued) Status = ProjectStatus.Processing;
        UpdatedAtUtc = now;
    }

    public void FinishProcessing(bool hasResults, bool cancelled, DateTime now)
    {
        Status = hasResults ? ProjectStatus.AwaitingReview : cancelled ? ProjectStatus.ReadyForProcessing : ProjectStatus.Failed;
        UpdatedAtUtc = now;
    }
}
