using System.Globalization;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class LandingBrowserTests
{
    [Fact]
    public async Task HeroButtonsKeepTheirLabelsInsideCompactTouchTargets()
    {
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");
        await using var app = new PublicPageFactory();
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var browser = await playwright.Chromium.LaunchAsync(new() { Channel = channel ?? "chromium" });
        var page = await browser.NewPageAsync(new() { BaseURL = client.BaseAddress!.ToString(), ReducedMotion = ReducedMotion.Reduce });
        var screenshots = Environment.GetEnvironmentVariable("RAWNAQ_LANDING_SCREENSHOTS");
        if (!string.IsNullOrEmpty(screenshots))
            Directory.CreateDirectory(screenshots);

        foreach (var (width, height) in new[] { (320, 740), (390, 844), (1440, 1000) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var culture in new[] { "en", "ar" })
            {
                await page.GotoAsync($"/?culture={culture}");
                await page.EvaluateAsync("document.fonts.ready.then(() => true)");
                var actions = page.Locator(".landing-intro .ui-row");
                await Expect(actions.GetByRole(AriaRole.Link)).ToHaveCountAsync(2);
                await Expect(actions.Locator(".ui-button--primary")).ToHaveAttributeAsync("href", $"/Account/Register?culture={culture}");
                Assert.True(await actions.EvaluateAsync<bool>("""
                    row => Array.from(row.querySelectorAll('a')).every(button => {
                        const bounds = button.getBoundingClientRect();
                        const label = document.createRange();
                        label.selectNodeContents(button);
                        const text = label.getBoundingClientRect();
                        return bounds.height >= 44 && bounds.height <= 48 && bounds.left >= 0 && bounds.right <= innerWidth
                            && text.left >= bounds.left && text.right <= bounds.right
                            && text.top >= bounds.top && text.bottom <= bounds.bottom;
                    })
                    """), $"Hero buttons must fit at {width}px in {culture}.");
                if (width == 390)
                    Assert.True(await actions.EvaluateAsync<bool>("row => row.firstElementChild.offsetTop === row.lastElementChild.offsetTop"),
                        $"Hero buttons must sit side by side at {width}px in {culture}.");

                if (!string.IsNullOrEmpty(screenshots))
                    await page.Locator(".landing-intro").ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"hero-{width}-{culture}.png") });
            }
        }
    }

    [Fact]
    public async Task ComparisonAndJourneyWorkWithKeyboardScrollAndReducedMotion()
    {
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");
        await using var app = new PublicPageFactory("Development");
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
        await Expect(page.Locator("[data-journey]")).ToHaveAttributeAsync("data-motion", "");
        var initial = await ReadHeightAsync();
        await page.Mouse.WheelAsync(0, 540);
        var height = initial;
        for (var attempt = 0; attempt < 30 && height <= initial; attempt++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            height = await ReadHeightAsync();
        }
        Assert.True(height > initial, "The visible path must advance after scrolling.");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await Expect(page.Locator("[data-route-reveal]")).ToHaveAttributeAsync("height", "1000");
        await Expect(page.Locator(".route-shine")).ToBeHiddenAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/?culture=en");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));

        async Task<double> ReadHeightAsync() => double.Parse(
            (await page.Locator("[data-route-reveal]").GetAttributeAsync("height"))!, CultureInfo.InvariantCulture);
    }
}
