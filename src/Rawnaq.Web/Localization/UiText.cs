using Microsoft.Extensions.Localization;

namespace Rawnaq.Web.Localization;

public sealed class UiText(IStringLocalizer<SharedResources> resources)
{
    public string this[string key, params object[] args]
    {
        get
        {
            var value = resources[key, args];
            if (!value.ResourceNotFound) return value.Value;

            // An older or newer audit writer may use a code this build does not know.
            var fallback = key switch
            {
                _ when key.StartsWith("Platform.Action.", StringComparison.Ordinal) => "Platform.UnknownAction",
                _ when key.StartsWith("Platform.EntityType.", StringComparison.Ordinal) => "Platform.UnknownTarget",
                _ when key.StartsWith("Platform.Reason.", StringComparison.Ordinal) => "Platform.UnknownReason",
                _ => "Ui.Unavailable"
            };
            return resources[fallback].Value;
        }
    }
}
