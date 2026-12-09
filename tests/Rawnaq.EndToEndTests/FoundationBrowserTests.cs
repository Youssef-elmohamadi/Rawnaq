using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class FoundationBrowserTests
{
    [Fact]
    public async Task MerchantCanSwitchLanguagesAndSeeLocalizedValidation()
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
        await page.GotoAsync("/");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "ltr");
        await page.Locator(".landing-verification summary").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Check input" }).ClickAsync();
        await Expect(page.Locator("#display-name-error")).ToHaveTextAsync("Enter a display name.");

        await page.GetByRole(AriaRole.Button, new() { Name = "العربية" }).ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "ar");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
        await page.Locator(".landing-verification summary").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "تحقق من الإدخال" }).ClickAsync();
        await Expect(page.Locator("#display-name-error")).ToHaveTextAsync("أدخل اسم العرض.");

        await page.GetByLabel("اسم العرض").FillAsync("رونق");
        await page.GetByRole(AriaRole.Button, new() { Name = "تحقق من الإدخال" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("الإدخال صالح.");

        await page.GetByRole(AriaRole.Button, new() { Name = "English" }).ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "ltr");
        await page.ReloadAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "en");
    }
}
