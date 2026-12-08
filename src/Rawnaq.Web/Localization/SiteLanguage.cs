namespace Rawnaq.Web.Localization;

internal static class SiteLanguage
{
    public const string English = "en";
    public const string Arabic = "ar";

    public static bool IsSupported(string? culture) => culture is English or Arabic;
}
