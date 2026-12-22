using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class DesignSystemBrowserTests
{
    [Fact]
    public async Task ComponentsAndLayoutsWorkInBothDirectionsAndAllThemes()
    {
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");

        await using var app = new PublicPageFactory("Development");
        app.UseKestrel(0);
        using var client = app.CreateClient();
        var baseUrl = client.BaseAddress!;
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(channel) ? "chromium" : channel
        });
        await using var context = await browser.NewContextAsync(new() { BaseURL = baseUrl.ToString() });
        var page = await context.NewPageAsync();
        var external = new List<string>();
        var errors = new List<string>();
        page.Request += (_, request) =>
        {
            if (new Uri(request.Url).Authority != baseUrl.Authority)
                external.Add(request.Url);
        };
        page.PageError += (_, error) => errors.Add(error);

        foreach (var (shell, layout) in new[] { ("public", "public"), ("auth", "authentication"),
            ("customer", "customer"), ("admin", "administration") })
        {
            await page.GotoAsync($"/DesignSystem?shell={shell}");
            await Expect(page.Locator($"[data-layout='{layout}']")).ToBeVisibleAsync();
        }

        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/DesignSystem?shell=customer&culture=en");
        var dashboard = page.Locator("[data-dashboard][data-layout='customer']");
        var toggle = dashboard.Locator("[data-side-toggle]:visible");
        var drawer = dashboard.Locator("dialog.dash-drawer");
        await Expect(toggle).ToBeVisibleAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(drawer).ToBeHiddenAsync();
        await Expect(dashboard.Locator("[data-shell-sidebar] nav")).ToBeHiddenAsync();
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(drawer).ToBeVisibleAsync();
        await Expect(drawer).ToHaveAttributeAsync("open", "");
        await Expect(drawer.GetByRole(AriaRole.Navigation, new() { Name = "Navigation", Exact = true })).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(drawer).ToBeHiddenAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(toggle).ToBeFocusedAsync();

        var languagePicker = dashboard.Locator(".language-picker");
        await languagePicker.Locator("summary").ClickAsync();
        await languagePicker.Locator("a[lang=ar]").ClickAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", "rtl");
        Assert.Contains("shell=customer", page.Url);

        await page.GotoAsync("/Account/Login?culture=en");
        await Expect(page.Locator(".ui-auth-story")).ToBeHiddenAsync();
        await Expect(page.Locator(".ui-password-control #login-password + button")).ToBeVisibleAsync();
        await page.SetViewportSizeAsync(1440, 1000);
        await Expect(page.Locator(".ui-auth-story")).ToBeVisibleAsync();
        await Expect(page.Locator(".ui-theme-form [aria-pressed=true]")).ToHaveCountAsync(1);

        var screenshotDirectory = Environment.GetEnvironmentVariable("RAWNAQ_UI_SCREENSHOTS");
        if (!string.IsNullOrWhiteSpace(screenshotDirectory))
            Directory.CreateDirectory(screenshotDirectory);

        foreach (var (device, width, height) in new[] { ("desktop", 1440, 1000),
            ("tablet", 768, 1024), ("mobile", 390, 844) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var (language, direction) in new[] { ("en", "ltr"),
                ("ar", "rtl") })
            {
                await page.GotoAsync($"/DesignSystem?culture={language}");
                foreach (var theme in new[] { "light", "dark" })
                {
                    await SetTheme(theme);
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("lang", language);
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", direction);
                    await Expect(page.Locator(theme == "dark" ? ".ui-brand-dark" : ".ui-brand-light")).ToBeVisibleAsync();
                    await Expect(page.Locator("html")).ToHaveCSSAsync("background-color",
                        theme == "dark" ? "rgb(15, 23, 42)" : "rgb(248, 250, 252)");
                    Assert.True(await page.EvaluateAsync<bool>(
                        "document.documentElement.scrollWidth <= window.innerWidth"));
                    Assert.DoesNotContain("Ui.", await page.Locator("main").InnerTextAsync());
                    if (!string.IsNullOrWhiteSpace(screenshotDirectory))
                    {
                        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
                        await page.ScreenshotAsync(new()
                        {
                            Path = Path.Combine(screenshotDirectory, $"{device}-{language}-{theme}.png"),
                            FullPage = true,
                            Animations = ScreenshotAnimations.Disabled
                        });
                    }
                }
            }
        }

        await page.GotoAsync("/DesignSystem?culture=en");
        await SetTheme("system");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce });
        await Expect(page.Locator("html")).ToHaveCSSAsync("background-color", "rgb(15, 23, 42)");
        await Expect(page.Locator(".ui-skeleton").First).ToHaveCSSAsync("animation-name", "none");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await Expect(page.Locator("html")).ToHaveCSSAsync("background-color", "rgb(248, 250, 252)");
        await page.ReloadAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "system");

        var dialogButton = page.GetByRole(AriaRole.Button, new() { Name = "Open dialog" });
        await dialogButton.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByRole(AriaRole.Dialog)).ToBeHiddenAsync();
        await Expect(dialogButton).ToBeFocusedAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Show or hide password" }).ClickAsync();
        await Expect(page.GetByLabel("Password", new() { Exact = true })).ToHaveAttributeAsync("type", "text");
        await page.GetByRole(AriaRole.Button, new() { Name = "Show notification" }).ClickAsync();
        await Expect(page.Locator("#ui-feedback").GetByText("Input is valid.")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Check input" }).ClickAsync();
        await Expect(page.Locator("#design-name-error")).ToHaveTextAsync("Enter a display name.");
        await Expect(page.Locator(".validation-summary-errors")).ToContainTextAsync("Enter a display name.");

        await page.GotoAsync("/DesignSystem?culture=ar");
        await page.GetByRole(AriaRole.Button, new() { Name = "تحقق من الإدخال" }).ClickAsync();
        await Expect(page.Locator("#design-name-error")).ToHaveTextAsync("أدخل اسم العرض.");
        await Expect(page.Locator(".ui-directional").First).ToHaveCSSAsync("transform", "matrix(-1, 0, 0, 1, 0, 0)");
        Assert.True(await page.Locator("img.ui-icon").EvaluateAllAsync<bool>("async icons => icons.length > 0 && (await Promise.all(icons.map(icon => icon.decode().then(() => icon.naturalWidth > 0)))).every(Boolean)"));
        Assert.Empty(external);
        Assert.Empty(errors);

        async Task SetTheme(string theme)
        {
            await page.Locator($"[data-theme-choice={theme}]").ClickAsync();
            await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
        }
    }

    [Fact]
    public async Task ComponentPreviewIsUnavailableInProduction()
    {
        var dpRoot = Path.Combine(Path.GetTempPath(), "rawnaq-dp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dpRoot);
        var keysDir = Path.Combine(dpRoot, "keys");
        var pfxPath = Path.Combine(dpRoot, "dp.pfx");
        var pfxPassword = Guid.NewGuid().ToString("N");
        using (var rsa = RSA.Create(2048))
        {
            var req = new CertificateRequest("CN=RawnaqTestDP", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            await File.WriteAllBytesAsync(pfxPath, cert.Export(X509ContentType.Pfx, pfxPassword), TestContext.Current.CancellationToken);
        }

        try
        {
            await using var app = new PublicPageFactory()
                .WithWebHostBuilder(host =>
                {
                    host.UseEnvironment("Production");
                    host.UseSetting("DataProtection:KeysDirectory", keysDir);
                    host.UseSetting("DataProtection:CertificatePath", pfxPath);
                    host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
                });
            using var client = app.CreateClient();
            using var response = await client.GetAsync("/DesignSystem", TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
            using var navigation = await client.GetAsync("/Development/Navigation", TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, navigation.StatusCode);
        }
        finally
        {
            if (Directory.Exists(dpRoot))
                Directory.Delete(dpRoot, recursive: true);
        }
    }
}
