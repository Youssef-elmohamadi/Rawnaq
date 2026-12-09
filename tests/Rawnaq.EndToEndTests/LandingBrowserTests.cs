using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class LandingBrowserTests
{
    [Fact]
    public async Task ComparisonAndJourneyWorkWithKeyboardScrollAndReducedMotion()
    {
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");
        using var app = new WebApplicationFactory<Program>();
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel ?? "chromium" });
        var page = await browser.NewPageAsync(new() { BaseURL = client.BaseAddress!.ToString() });
        await page.GotoAsync("/?culture=ar");
        var slider = page.GetByRole(AriaRole.Slider);
        await slider.FocusAsync();
        await slider.PressAsync("End");
        await Expect(slider).ToHaveValueAsync("100");
        await Expect(page.Locator("[data-comparison]")).ToHaveCSSAsync("--comparison-position", "100%");
        await page.Locator("[data-photo]").Last.ClickAsync();
        await Expect(page.Locator("[data-output]")).ToHaveAttributeAsync("src", "/brand/authentication-registration.jpg");
        await Expect(page.Locator("[data-journey] > ol > li")).ToHaveCountAsync(5);
        await page.Locator("#workflow").ScrollIntoViewIfNeededAsync();
        await page.WaitForFunctionAsync("document.querySelector('[data-journey]').hasAttribute('data-motion')");
        var initial = await page.Locator("[data-route-reveal]").GetAttributeAsync("height");
        await page.Mouse.WheelAsync(0, 540);
        await page.WaitForFunctionAsync("height => +document.querySelector('[data-route-reveal]').getAttribute('height') > +height", initial);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await Expect(page.Locator("[data-route-reveal]")).ToHaveAttributeAsync("height", "1000");
        await Expect(page.Locator(".route-shine")).ToBeHiddenAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/?culture=en");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }
}
