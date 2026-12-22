using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Rawnaq.Application.Accounts;
using System.Text.RegularExpressions;
using static Microsoft.Playwright.Assertions;

namespace Rawnaq.EndToEndTests;

[Collection("BrowserHost")]
public sealed class RegistrationBrowserTests
{
    [Fact]
    public async Task RegistrationPagesValidateInputsAndUseSharedLayoutsAndThemes()
    {
        using var playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("RAWNAQ_TEST_BROWSER");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(channel) || File.Exists(playwright.Chromium.ExecutablePath),
            "Playwright Chromium must be installed for browser validation.");

        var registration = new RegistrationProbe();
        await using var app = new PublicPageFactory().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureServices(services => services.AddSingleton<IRegistration>(registration));
        });
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = string.IsNullOrWhiteSpace(channel) ? "chromium" : channel
        });
        await using var context = await browser.NewContextAsync(new() { BaseURL = client.BaseAddress!.ToString() });
        var page = await context.NewPageAsync();
        var screenshots = Environment.GetEnvironmentVariable("RAWNAQ_REGISTRATION_SCREENSHOTS");
        if (!string.IsNullOrEmpty(screenshots))
            Directory.CreateDirectory(screenshots);

        foreach (var (device, width, height) in new[] { ("desktop", 1440, 1000), ("tablet", 768, 1024), ("mobile", 390, 844) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var (culture, direction) in new[] { ("en", "ltr"), ("ar", "rtl") })
            {
                foreach (var theme in new[] { "light", "dark" })
                {
                    await page.GotoAsync($"/Account/Register?culture={culture}");
                    await page.Locator($"[data-theme-choice={theme}]").ClickAsync();
                    await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
                    foreach (var route in new[] { "Register", "CheckEmail", "Confirm", "Resend" })
                    {
                        await page.GotoAsync($"/Account/{route}?culture={culture}");
                        await Expect(page.Locator("[data-layout=authentication]")).ToBeVisibleAsync();
                        await Expect(page.Locator("html")).ToHaveAttributeAsync("dir", direction);
                        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                        Assert.DoesNotContain("Registration.", await page.Locator("main").InnerTextAsync());
                        if (!string.IsNullOrEmpty(screenshots))
                        {
                            await page.EvaluateAsync("document.fonts.ready.then(() => true)");
                            await page.ScreenshotAsync(new()
                            {
                                Path = Path.Combine(screenshots, $"{route.ToLowerInvariant()}-{device}-{culture}-{theme}.png"),
                                FullPage = true, Animations = ScreenshotAnimations.Disabled
                            });
                        }
                    }
                }
            }
        }

        foreach (var (culture, emailError, mismatch) in new[]
        {
            ("en", "Enter a valid email address.", "The passwords must match."),
            ("ar", "أدخل بريدًا إلكترونيًا صالحًا.", "يجب أن تتطابق كلمتا المرور.")
        })
        {
            await page.GotoAsync($"/Account/Register?culture={culture}");
            var form = page.Locator("main form");
            Assert.False(await form.EvaluateAsync<bool>("form => form.checkValidity()"));
            foreach (var id in new[] { "Input_Name", "Input_Email", "registration-password",
                "registration-confirmation", "Input_AcceptTerms", "Input_AcceptPrivacy" })
            {
                var field = page.Locator("#" + id);
                Assert.True(await field.EvaluateAsync<bool>("field => field.validity.valueMissing"));
                var message = await field.EvaluateAsync<string>("field => field.validationMessage");
                Assert.Equal(await field.GetAttributeAsync("data-required-message"), message);
                Assert.DoesNotContain("Registration.", message);
            }
            await form.EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
            foreach (var field in new[] { "name", "email", "password", "confirmation", "terms", "privacy" })
                await Expect(page.Locator($"#{field}-error")).ToHaveClassAsync(new Regex(@"\bfield-validation-error\b"));
            await Expect(page.Locator(".validation-summary-errors li")).ToHaveCountAsync(6);

            await page.Locator("#Input_Name").FillAsync("Test merchant");
            await page.Locator("#Input_Email").FillAsync("invalid");
            await page.Locator("#registration-password").FillAsync("a long example passphrase");
            await page.Locator("#registration-confirmation").FillAsync("another passphrase");
            await page.Locator("#Input_AcceptTerms").CheckAsync();
            await page.Locator("#Input_AcceptPrivacy").CheckAsync();
            Assert.False(await form.EvaluateAsync<bool>("form => form.checkValidity()"));
            await form.EvaluateAsync("form => { form.noValidate = true; form.requestSubmit(); }");
            await Expect(page.Locator("#email-error")).ToHaveTextAsync(emailError);
            await Expect(page.Locator("#confirmation-error")).ToHaveTextAsync(mismatch);
            await Expect(page.Locator("#Input_Name")).ToHaveValueAsync("Test merchant");
            await Expect(page.Locator("#Input_Email")).ToHaveValueAsync("invalid");
            // Submit directly to exercise the independent server validator and secret redaction.
            await form.EvaluateAsync("form => HTMLFormElement.prototype.submit.call(form)");
            await Expect(page.Locator("#confirmation-error")).ToHaveTextAsync(mismatch);
            await Expect(page.Locator("#registration-password")).ToHaveValueAsync("");
            await Expect(page.Locator("#registration-confirmation")).ToHaveValueAsync("");
        }

        await page.GotoAsync("/Account/Register?culture=en&returnUrl=https://example.invalid/");
        await page.Locator("#Input_Name").FillAsync("Test merchant");
        await page.Locator("#Input_Email").FillAsync("merchant@example.invalid");
        await page.Locator("#registration-password").FillAsync("a long example passphrase");
        await page.Locator("#registration-confirmation").FillAsync("a long example passphrase");
        await Expect(page.Locator("meter")).ToHaveAttributeAsync("value", "3");
        await page.GetByRole(AriaRole.Button, new() { Name = "Show or hide password" }).First.ClickAsync();
        await Expect(page.Locator("#registration-password")).ToHaveAttributeAsync("type", "text");
        await page.Locator("#Input_AcceptTerms").CheckAsync();
        await page.Locator("#Input_AcceptPrivacy").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Create account" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Check your email" })).ToBeVisibleAsync();
        Assert.Equal(1, registration.Created);
        Assert.DoesNotContain(await context.CookiesAsync(), cookie => cookie.Name == "__Host-Rawnaq.Identity");

        await page.GotoAsync("/Account/Confirm?culture=en#1.testToken");
        await page.WaitForURLAsync("**/Account/Confirm?culture=en&flow=*");
        Assert.DoesNotContain("testToken", page.Url);
        await Expect(page.Locator("input[name=token]")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Confirm email" }).ClickAsync();
        await Expect(page.GetByText("Your email is confirmed.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task RegistrationFailsClosedInProductionAndConfirmPostRequiresAntiforgery()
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
            await using var production = new PublicPageFactory()
                .WithWebHostBuilder(host =>
                {
                    host.UseEnvironment("Production");
                    host.UseSetting("DataProtection:KeysDirectory", keysDir);
                    host.UseSetting("DataProtection:CertificatePath", pfxPath);
                    host.UseSetting("DataProtection:CertificatePassword", pfxPassword);
                });
            using var productionClient = production.CreateClient();
            using var unavailable = await productionClient.GetAsync("/Account/Register", TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.NotFound, unavailable.StatusCode);
        }
        finally
        {
            if (Directory.Exists(dpRoot))
                Directory.Delete(dpRoot, recursive: true);
        }

        await using var testing = new PublicPageFactory();
        using var client = testing.CreateClient();
        using var fields = new FormUrlEncodedContent(new Dictionary<string, string> { ["userId"] = "1", ["token"] = "invalid" });
        foreach (var route in new[] { "/Account/Confirm", "/Account/Confirm?handler=Stage" })
        {
            using var rejected = await client.PostAsync(route, fields, TestContext.Current.CancellationToken);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, rejected.StatusCode);
        }
    }

    private sealed class RegistrationProbe : IRegistration
    {
        public int Created { get; private set; }

        public Task<RegistrationOutcome> RegisterAsync(MerchantRegistration request, Uri page, CancellationToken cancellationToken)
        {
            Created++;
            return Task.FromResult(RegistrationOutcome.Accepted);
        }

        public Task ResendAsync(string email, Uri page, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> ConfirmAsync(long userId, string token, CancellationToken cancellationToken) =>
            Task.FromResult(userId == 1 && token == "testToken");
    }
}
