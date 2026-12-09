using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class FoundationBrowserTests
{
    [Fact]
    public async Task PublicHomeUsesRealNavigationAndContainsNoTestTools()
    {
        using var playwright = await Playwright.CreateAsync();
        var browserChannel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(browserChannel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");

        using var app = new WebApplicationFactory<Program>();
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(browserChannel) ? "chromium" : browserChannel
        });
        var page = await browser.NewPageAsync(new() { BaseURL = client.BaseAddress!.ToString() });
        foreach (var (culture, direction) in new[] { ("en", "ltr"), ("ar", "rtl") })
        {
            await page.GotoAsync("/?culture=" + culture);
            await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", direction);
            await Expect(page.Locator("main form, #display-name-error, a[href*='DesignSystem'], a[href*='/Development/']")).ToHaveCountAsync(0);
            await Expect(page.Locator("#workflow")).ToBeVisibleAsync();
        }
    }
}