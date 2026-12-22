using Rawnaq.Domain.Stores;

namespace Rawnaq.Application.Stores;

public static class StoreValidation
{
    public const int MaxLogoBytes = 2 * 1024 * 1024;

    public static IReadOnlyDictionary<string, string> Validate(StoreInput input, bool identity)
    {
        var errors = new Dictionary<string, string>();
        void Text(string field, string? value, int max, bool multiline = false)
        {
            if (value is not null && (value.Length > max ||
                value.Any(c => char.IsControl(c) && !(multiline && c is '\r' or '\n' or '\t'))))
                errors[field] = "Store.InvalidText";
        }
        void Choice<T>(string field, T? selected) where T : struct, Enum
        {
            if (selected is { } value && !Enum.IsDefined(value)) errors[field] = "Store.InvalidChoice";
        }
        void Color(string field, string? value)
        {
            if (Clean(value) is { } hex && (hex.Length != 7 || hex[0] != '#' || !hex.Skip(1).All(char.IsAsciiHexDigit)))
                errors[field] = "Store.InvalidColor";
        }

        if (identity)
        {
            if (string.IsNullOrWhiteSpace(input.Name)) errors["Name"] = "Store.NameRequired";
            else Text("Name", input.Name, 160);
            if (Clean(input.Website) is { } website && !ValidWebsite(website))
                errors["Website"] = "Store.InvalidWebsite";
            Choice("Platform", input.Platform);
            Text("Category", input.Category, 120);
            Text("Description", input.Description, 1000, multiline: true);
        }
        Color("PrimaryColor", input.Profile.PrimaryColor);
        Color("SecondaryColor", input.Profile.SecondaryColor);
        Text("Audience", input.Profile.Audience, 400, multiline: true);
        Choice("Language", input.Profile.Language);
        Choice("Tone", input.Profile.Tone);
        Text("Instructions", input.Profile.Instructions, 2000, multiline: true);
        return errors;
    }

    private static bool ValidWebsite(string url) => url.Length <= 500 && !url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\') &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme is "http" or "https") &&
        uri.HostNameType == UriHostNameType.Dns && uri.UserInfo.Length == 0;

    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static StoreProfile Normalize(StoreProfile profile) => profile with
    {
        PrimaryColor = Clean(profile.PrimaryColor)?.ToUpperInvariant(),
        SecondaryColor = Clean(profile.SecondaryColor)?.ToUpperInvariant(),
        Audience = Clean(profile.Audience),
        Instructions = Clean(profile.Instructions)
    };
}
