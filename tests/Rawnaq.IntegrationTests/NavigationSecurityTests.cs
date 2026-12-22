using System.Net;
using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Tests;

namespace Rawnaq.IntegrationTests;

public sealed class NavigationSecurityTests
{
    private readonly CancellationToken cancellation = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/Account/Confirm", "data-confirmation-link")]
    [InlineData("/Account/Password/reset", "data-password-recovery")]
    [InlineData("/Account/AcceptTeamInvitation", "data-team-invitation")]
    [InlineData("/Account/ConfirmEmailChange", "data-email-change")]
    public async Task SwitchingPreferencesKeepsOnlyStagedState(string path, string stageMarker)
    {
        var proof = new string('A', 64);
        var capture = new HostLog(proof);
        await using var app = new PublicPageFactory().WithWebHostBuilder(host =>
            host.ConfigureLogging(logging => logging.AddProvider(capture)));
        using var client = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var initial = await client.GetStringAsync($"{path}?culture=en&To%6Ben={proof}&userId=42", cancellation);
        Assert.Contains(stageMarker, initial);
        Assert.DoesNotContain(proof, initial);

        using var unsolicited = app.CreateClient(new() { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var blank = await unsolicited.GetStringAsync(path, cancellation);
        using var rejected = await PostAsync(unsolicited, $"{path}?handler=Stage&token={proof}&userId=42", blank, new());
        Assert.DoesNotContain("flow=", rejected.Headers.Location?.OriginalString ?? "");
        Assert.False(rejected.Headers.TryGetValues("Set-Cookie", out var cookies) &&
            cookies.Any(cookie => cookie.StartsWith("Rawnaq.EmailConfirmation=") ||
                cookie.StartsWith("Rawnaq.PasswordRecovery=") || cookie.StartsWith("__Host-Rawnaq.Team.") ||
                cookie.StartsWith("__Host-Rawnaq.EmailChange=")));
        using var stage = await PostAsync(client, path + "?handler=Stage&culture=en", initial,
            new() { ["token"] = proof, ["userId"] = "42" });
        Assert.Equal(HttpStatusCode.Redirect, stage.StatusCode);
        var destination = stage.Headers.Location!.OriginalString;
        Assert.DoesNotContain(proof, destination);
        var flow = QueryHelpers.ParseQuery(new Uri(client.BaseAddress!, destination).Query)["flow"].ToString();
        Assert.True(Guid.TryParse(flow, out _));
        Assert.Contains(stage.Headers.GetValues("Set-Cookie"), value =>
            value.Contains("httponly", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("secure", StringComparison.OrdinalIgnoreCase) && !value.Contains(proof));

        var dirty = destination + $"&token={proof}&code={proof}&invitationToken={proof}&other={proof}&handler={proof}&ui-culture={proof}";
        var pending = await client.GetStringAsync(dirty, cancellation);
        Assert.DoesNotContain(proof, pending);
        Assert.DoesNotContain(stageMarker, pending);
        var arabic = WebUtility.HtmlDecode(Regex.Match(pending, "href=\"([^\"]+)\" lang=\"ar\"").Groups[1].Value);
        Assert.Contains("flow=" + flow, arabic);
        Assert.DoesNotContain(proof, arabic);
        Assert.Contains("flow=" + flow, WebUtility.HtmlDecode(pending));
        var translated = await client.GetStringAsync(arabic, cancellation);
        Assert.Contains("dir=\"rtl\"", translated);
        Assert.DoesNotContain(stageMarker, translated);
        Assert.Contains("flow=" + flow, translated);
        using var theme = await PostAsync(client, "/Preferences", translated,
            new() { ["theme"] = "dark", ["returnUrl"] = arabic + "&token=" + proof + "#" + proof });
        Assert.Equal(HttpStatusCode.Redirect, theme.StatusCode);
        var next = theme.Headers.Location!.OriginalString;
        Assert.Contains("flow=" + flow, next);
        Assert.DoesNotContain(proof, next);
        var final = await client.GetStringAsync(next, cancellation);
        Assert.Contains("data-theme=\"dark\"", final);
        Assert.DoesNotContain(stageMarker, final);
        Assert.False(capture.FoundProof);
    }

    [Fact]
    public async Task NestedReturnUrlsAndAnonymousChallengesCannotRelayProofs()
    {
        const string marker = "synthetic-proof-must-not-propagate";
        var capture = new HostLog(marker);
        await using var app = new PublicPageFactory().WithWebHostBuilder(host =>
            host.ConfigureLogging(logging => logging.AddProvider(capture)));
        using var client = app.CreateClient(new() { AllowAutoRedirect = false });
        var flow = Guid.NewGuid().ToString("N");
        var target = $"/Account/AcceptTeamInvitation?flow={flow}&token={marker}#{marker}";
        var login = "/Account/Login?returnUrl=" + Uri.EscapeDataString(target);
        var html = await client.GetStringAsync(login + $"&handler={marker}&unused={marker}&culture={marker}", cancellation);
        Assert.Contains(flow, html);
        Assert.DoesNotContain(marker, html);
        foreach (var page in new[] { "/Account/Scopes", "/Admin", "/Account/Home" })
        {
            using var response = await client.GetAsync(page + $"?resetToken={marker}&code={marker}&next={Uri.EscapeDataString(target)}&ticket={marker}", cancellation);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.DoesNotContain(marker, response.Headers.Location!.OriginalString);
        }
        foreach (var redirect in new[] { login, "//example.invalid/" + marker, "/Account/Scopes?flow=" + marker,
            "/Account/Password/reset?handler=Stage&token=" + marker, "/%2Fexample.invalid/" + marker })
        {
            using var theme = await PostAsync(client, "/Preferences", html, new() { ["theme"] = "system", ["returnUrl"] = redirect });
            Assert.Equal(HttpStatusCode.Redirect, theme.StatusCode);
            Assert.DoesNotContain(marker, theme.Headers.Location!.OriginalString);
        }
        Assert.False(capture.FoundProof);
    }

    [Theory]
    [InlineData("Testing", "/?culture=en")]
    [InlineData("Development", "/?culture=en")]
    [InlineData("Development", "/DesignSystem?shell=customer&culture=en")]
    public async Task PublicKestrelHostShutsDownAfterMailWorkerTicksWithoutDatabase(string environment, string path)
    {
        var capture = new HostLog();
        var connections = new ConnectionObserver();
        await using (var app = new PublicPageFactory(environment).WithWebHostBuilder(host =>
        {
            host.ConfigureLogging(logging => logging.AddProvider(capture));
            host.ConfigureServices(services => services.ConfigureDbContext<RawnaqDbContext>(
                options => options.AddInterceptors(connections)));
        }))
        {
            await ExercisePublicHostAsync(app, path);
        }
        Assert.Null(capture.WorkerFailure);
        Assert.Equal(0, connections.Attempts);
    }

    private async Task ExercisePublicHostAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> app, string path)
    {
        app.UseKestrel(0);
        using var client = app.CreateClient();
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<RawnaqDbContext>();
        Assert.True(string.IsNullOrEmpty(database.Database.GetConnectionString()));
        using var response = await client.GetAsync(path, cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (path.StartsWith("/DesignSystem", StringComparison.Ordinal))
        {
            var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(cancellation));
            Assert.Contains("shell=customer&culture=ar", html);
        }
        await Task.Delay(TimeSpan.FromMilliseconds(2200), cancellation);
        using var live = await client.GetAsync("/health/live", cancellation);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
    }

    private sealed class ConnectionObserver : DbConnectionInterceptor
    {
        public int Attempts;

        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result)
        {
            Interlocked.Increment(ref Attempts);
            return result;
        }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(ConnectionOpening(connection, eventData, result));
    }

    private async Task<HttpResponseMessage> PostAsync(HttpClient client, string url, string html, Dictionary<string, string> fields)
    {
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"");
        Assert.True(token.Success);
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(token.Groups[1].Value);
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(url, content, cancellation);
    }

    private sealed class HostLog(string? marker = null) : ILoggerProvider, ILogger
    {
        public bool FoundProof { get; private set; }
        public string? WorkerFailure { get; private set; }
        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        {
            if (marker is not null && formatter(state, error).Contains(marker)) FoundProof = true;
            if (level >= LogLevel.Error && error is not null)
                WorkerFailure = error.GetType().Name + " " + error.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Rawnaq."));
        }
        public void Dispose() { }
    }
}
