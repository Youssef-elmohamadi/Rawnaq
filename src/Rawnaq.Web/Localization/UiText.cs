using Microsoft.Extensions.Localization;

namespace Rawnaq.Web.Localization;

public sealed class UiText(IStringLocalizer<SharedResources> resources)
{
    public string this[string key, params object[] args]
    {
        get
        {
            var value = resources[key, args];
            return value.ResourceNotFound ? resources["Ui.Unavailable"].Value : value.Value;
        }
    }
}
