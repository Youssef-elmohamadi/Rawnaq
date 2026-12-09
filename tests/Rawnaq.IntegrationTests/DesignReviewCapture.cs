using Microsoft.Playwright;

namespace Rawnaq.IntegrationTests;

internal static class DesignReviewCapture
{
    internal static async Task SaveAsync(IPage page, string name)
    {
        var directory = Environment.GetEnvironmentVariable("RAWNAQ_REDESIGN_SCREENSHOTS");
        if (string.IsNullOrWhiteSpace(directory))
            return;

        Directory.CreateDirectory(directory);
        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
        await page.ScreenshotAsync(new()
        {
            FullPage = true,
            Animations = ScreenshotAnimations.Disabled,
            Path = Path.Combine(directory, name + ".png")
        });
    }
}
