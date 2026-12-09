using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Rawnaq.IntegrationTests;

public sealed class FoundationHttpTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task LivenessWorksWithoutMySqlAndReadinessReportsMissingConfiguration()
    {
        using var isolated = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, settings) =>
                settings.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = "" })));
        using var client = isolated.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        using var live = await client.GetAsync("/health/live", cancellationToken);
        using var ready = await client.GetAsync("/health/ready", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync(cancellationToken));
    }

    [Theory]
    [InlineData("en", "ltr", "Enter a display name.", "Display name must be 80 characters or fewer.")]
    [InlineData("ar", "rtl", "أدخل اسم العرض.", "يجب ألا يتجاوز اسم العرض 80 حرفًا.")]
    public async Task ValidationUsesActiveLanguage(string culture, string direction, string required, string tooLong)
    {
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        var page = await client.GetStringAsync($"/DesignSystem?culture={culture}", cancellationToken);
        Assert.Contains($"lang=\"{culture}\" dir=\"{direction}\"", page);

        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(token);

        await CheckValidation(" ", required);
        await CheckValidation(new string('x', 81), tooLong);

        async Task CheckValidation(string input, string expected)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["DisplayName"] = input
            });
            using var response = await client.PostAsync($"/DesignSystem?culture={culture}", content, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains(expected, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken)));
        }
    }

    [Theory]
    [InlineData("en", "Try again in a moment.")]
    [InlineData("ar", "حاول مرة أخرى بعد قليل.")]
    public async Task UnhandledExceptionUsesSafeLocalizedPage(string culture, string expected)
    {
        using var failingApp = factory.WithWebHostBuilder(builder => builder.ConfigureServices(
            services => services.Configure<MvcOptions>(options => options.Filters.Add(new ThrowOnHomeFilter()))));
        using var client = failingApp.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync($"/?culture={culture}", cancellationToken);
        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellationToken));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(expected, page);
        Assert.DoesNotContain(ThrowOnHomeFilter.InternalDetails, page);
    }

    private sealed class ThrowOnHomeFilter : IPageFilter
    {
        public const string InternalDetails = "Internal error details for verification.";

        public void OnPageHandlerSelected(PageHandlerSelectedContext context) { }

        public void OnPageHandlerExecuting(PageHandlerExecutingContext context)
        {
            if (context.ActionDescriptor.ViewEnginePath == "/Index")
                throw new InvalidOperationException(InternalDetails);
        }

        public void OnPageHandlerExecuted(PageHandlerExecutedContext context) { }
    }
}
