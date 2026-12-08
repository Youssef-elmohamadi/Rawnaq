namespace Rawnaq.Web.Presentation;

public enum ButtonVariant { Primary, Secondary, Tertiary, Destructive }
public enum FeedbackKind { Info, Success, Warning, Error }

public sealed record ButtonSpec(string Text, ButtonVariant Variant = ButtonVariant.Primary,
    bool Disabled = false, bool Busy = false, bool Submit = false, string? DialogId = null);

public sealed record IconSpec(string Name, bool Directional = false);

public sealed record FeedbackSpec(string Message, FeedbackKind Kind = FeedbackKind.Info);

public sealed record StatusSpec(string Title, string Description, FeedbackKind Kind = FeedbackKind.Info);

public sealed record ProgressSpec(string Label, int? Percent = null);

public sealed record BreadcrumbSpec(string Label, string? Href = null);

public sealed record FieldSpec(string Id, string Label, string Type = "text", string? Name = null, bool Disabled = false,
    string? ErrorId = null, bool Required = false, bool ShowStrength = false,
    int? MinimumLength = null, int? MaximumLength = null,
    string? RequiredMessage = null, string? LengthMessage = null, string? MatchId = null, string? MatchMessage = null,
    string Autocomplete = "new-password");

public sealed record PaginationSpec(int Current, int Total);

public sealed record TableSpec(string Label, string NameHeader, string StateHeader, IReadOnlyList<(string Name, string State)> Rows);

public sealed record SelectSpec(string Id, string Label, IReadOnlyList<(string Value, string Label)> Options,
    string? Name = null, string? Selected = null);

public sealed record ChoiceSpec(string Id, string Label, string Kind, string? Name = null, string? Value = null,
    bool Selected = false);

public sealed record DialogSpec(string Id, string Title, string Message);

public sealed record DisclosureSpec(string Label, string? Detail = null, IReadOnlyList<BreadcrumbSpec>? Links = null);

public sealed record TooltipSpec(string Id, string Label, string Detail);
