using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Billing;
using Rawnaq.Application.Processing;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Billing;
using Rawnaq.Domain.Processing;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Processing;
using Rawnaq.Infrastructure.Projects;
using Rawnaq.Worker;
using SkiaSharp;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class AiProcessingTests
{
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;
    private const string ValidText = """{"text":"Cotton tote","keywords":["Cotton"],"missing":[]}""";

    [Fact]
    public void Schema_rejects_markup_unknown_properties_and_unsupported_facts()
    {
        var facts = GeminiDemoAdapter.Sample("en") with { ProductName = "Cotton tote" };
        Assert.NotNull(AiContracts.ValidateOutput(ValidText, BillingService.ProductTitle, facts));
        Assert.Null(AiContracts.ValidateOutput(ValidText.Replace("Cotton tote", "Waterproof cotton tote"), BillingService.ProductTitle, facts));
        Assert.Null(AiContracts.ValidateOutput(ValidText.Replace("Cotton tote", "<script>Cotton tote</script>"), BillingService.ProductTitle, facts));
        Assert.Null(AiContracts.ValidateOutput(ValidText.Replace("\"text\"", "\"unknown\""), BillingService.ProductTitle, facts));
        Assert.Null(AiContracts.ValidateOutput(ValidText.Replace("Cotton tote", "Warranty 24 months"), BillingService.Translation, facts));
        Assert.False(AiContracts.ValidateTemplate("Unknown {{AccessToken}}"));
        Assert.True(AiContracts.ValidateTemplate("Use {{ProductName}} in {{Language}}"));
        Assert.False(AiContracts.LocalModel("some-model:cloud"));
        Assert.False(AiContracts.Supports(AiProviderKind.LocalImage, BillingService.BackgroundGeneration));
        Assert.Throws<ArgumentException>(() => new OllamaProvider("https://example.invalid", ["qwen2.5:1.5b"]));
    }

    [Fact]
    public async Task Local_image_operations_create_a_cutout_and_preserve_the_original()
    {
        var token = TestContext.Current.CancellationToken;
        using var source = SyntheticImage();
        var original = source.ToArray();
        using var destination = new MemoryStream();
        Assert.Null(await new LocalImages().ProcessAsync(source, destination, BillingService.BackgroundRemoval,
            new(128, 14, AiImageFormat.Png), token));
        using var decoded = SKBitmap.Decode(destination.ToArray());
        Assert.Equal(128, decoded.Width);
        Assert.Equal(0, decoded.GetPixel(0, 0).Alpha);
        Assert.Equal(SKColors.Red, decoded.GetPixel(64, 64));
        Assert.Equal(original, source.ToArray());
        Assert.Equal(nameof(AiFailure.MissingDimensions), await new LocalImages().ProcessAsync(source, new MemoryStream(),
            BillingService.DimensionOverlay, new(128, 14), token));
    }

    [Fact(Skip = "Dedicated isolated database credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task Durable_processing_fences_workers_and_settles_only_successful_outputs()
    {
        var token = TestContext.Current.CancellationToken;
        var ddl = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.MigrationVariable);
        var runtime = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.RuntimeVariable);
        Assert.NotEqual(ddl.UserID, runtime.UserID);
        await using var db = new RawnaqDbContext(TestDatabase.Options(ddl.ConnectionString));
        await db.Database.MigrateAsync(token);
        Assert.False(db.Database.HasPendingModelChanges());
        await DatabaseSeeder.SeedAsync(db, token);
        var ownerWorkspace = new Account();
        ownerWorkspace.Rename("AI sandbox");
        var otherWorkspace = new Account();
        otherWorkspace.Rename("Isolated workspace");
        db.Accounts.AddRange(ownerWorkspace, otherWorkspace);
        await db.SaveChangesAsync(token);
        var workspace = ownerWorkspace.Id;
        var clock = new Clock(DateTimeOffset.UtcNow);
        var files = new SyntheticStorage();
        var services = new ServiceCollection();
        using var keys = new TestRing();
        using var rsa = RSA.Create(2048);
        using var certificate = new CertificateRequest("CN=RawnaqSyntheticGemini", rsa, HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        services.AddLogging().AddDataProtection().SetApplicationName("RawnaqSyntheticGemini")
            .PersistKeysToFileSystem(keys.Directory).ProtectKeysWithCertificate(certificate).UnprotectKeysWithAnyCertificate(certificate);
        services.AddSingleton<IHostEnvironment, TestEnvironment>();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddConfiguration(TestDatabase.Configuration)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AI:Gemini:Enabled"] = "false" }).Build());
        services.AddSingleton<IFileStorage>(files);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IEmailService, DummyEmail>();
        services.AddInfrastructure(runtime.ConnectionString);
        var writeFault = new FailOneResultWrite();
        services.ConfigureDbContext<RawnaqDbContext>(options => options.AddInterceptors(writeFault));
        var googleKey = Guid.NewGuid().ToString("N");
        var invocations = new List<string>();
        var responseStatus = HttpStatusCode.OK;
        var modelVersion = "v1";
        services.AddSingleton(new GeminiAdapter(new GeminiHttp(async request =>
        {
            if (request.Headers.GetValues("x-goog-api-key").Single() != googleKey)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (request.Method == HttpMethod.Get) return GeminiHttp.Json(new
            {
                models = new[] { "gemini-fixture-a", "gemini-fixture-b" }.Select(id =>
                    new { name = "models/" + id, version = modelVersion, supportedGenerationMethods = new[] { "generateContent" } })
            });
            invocations.Add(request.RequestUri!.AbsolutePath);
            var body = await request.Content!.ReadAsStringAsync(token);
            if (responseStatus != HttpStatusCode.OK) return new HttpResponseMessage(responseStatus);
            if (body.Contains("Reply with exactly OK"))
                return GeminiHttp.Json(new { candidates = new[] { new { finishReason = "STOP", content = new { parts = new[] { new { text = "OK" } } } } } });
            return GeminiHttp.Generation(body.Contains(AiContracts.SyntheticName) ? AiContracts.SyntheticName : "Cotton tote");
        })));
        var remoteCalls = 0;
        var rejectPrimary = false;
        services.AddSingleton(new ProviderGateway(new ConfigurationBuilder().Build(), new ProviderHttp(async request =>
        {
            Assert.Contains(request.RequestUri!.Host, new[] { "api.openai.com", "api.groq.com" });
            if (request.Method == HttpMethod.Get) return GeminiHttp.Json(new { data = new[] { new { id = "catalog/model-a" } } });
            Interlocked.Increment(ref remoteCalls);
            if (rejectPrimary && request.RequestUri.Host == "api.openai.com") return new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            var content = await request.Content!.ReadAsStringAsync(token);
            return MultiProviderTests.Response(content.Contains(AiContracts.SyntheticName) ? AiContracts.SyntheticName : "Cotton tote");
        })));
        services.AddScoped<IAuthenticationService, SyntheticAuthentication>();
        await using var provider = services.BuildServiceProvider();

        async Task<(long Id, ClaimsPrincipal User)> Actor(long? account, string role = PlatformAccess.SuperAdmin)
        {
            await using var scope = provider.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var address = $"{Guid.NewGuid():N}@example.invalid";
            var staff = account is null;
            var user = new RawnaqUser { Kind = staff ? UserKind.Staff : UserKind.Merchant, UserName = address, Email = address,
                EmailConfirmed = true, DisplayName = "Synthetic", TwoFactorEnabled = staff };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            if (staff) Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            else db.MerchantMemberships.Add(new() { AccountId = account!.Value, UserId = user.Id, Role = MerchantRole.Owner, JoinedAtUtc = clock.Utc });
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var session = Guid.NewGuid();
            var properties = new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] = key });
            db.AccountSessions.Add(new() { Id = session, UserId = user.Id, CreatedAtUtc = clock.Utc, LastActiveAtUtc = clock.Utc,
                ExpiresAtUtc = clock.Utc.AddHours(2), SecretHash = IdentitySessionEvents.SecretHash(properties)!, Device = "Other", Browser = "Other" });
            if (staff) db.PlatformSessionVerifications.Add(new() { SessionId = session, VerifiedAtUtc = clock.Utc });
            await db.SaveChangesAsync(token);
            return (user.Id, new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(staff ? IdentityAccess.StaffMfaClaim : IdentityAccess.MerchantClaim, "true"),
                new Claim(users.Options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp!),
                new Claim("fixture-session", key)
            ], "AiFixture")));
        }

        async Task<T> As<TPort, T>(ClaimsPrincipal? user, Func<TPort, Task<T>> action) where TPort : notnull
        {
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user ?? new() };
            try { return await action(scope.ServiceProvider.GetRequiredService<TPort>()); }
            finally { context.HttpContext = null; }
        }

        var owner = await Actor(workspace);
        var outsider = await Actor(otherWorkspace.Id);
        var admin = await Actor(null);
        Task<T> Setup<T>(Func<IProcessingAdministration, Task<T>> action) => As(admin.User, action);
        Task<T> Merchant<T>(Func<IProcessingOrchestrator, Task<T>> action) => As(owner.User, action);
        Task<T> Billing<T>(Func<IMerchantBilling, Task<T>> action) => As(owner.User, action);
        Task<T> Queue<T>(Func<IProcessingQueue, Task<T>> action) => As(null, action);
        Task<T> Finance<T>(Func<IFinanceAdministration, Task<T>> action) => As(admin.User, action);
        Assert.True((await Finance(port => port.AdjustAsync(workspace, CreditKind.ManualTopUp, 100, "Synthetic test", Guid.NewGuid(), token))).Succeeded);
        var rate = new RateInput("اختبار", "Fixture", PriceUnit.Image, 10, null, "EGP", true, true, clock.Utc.AddMinutes(-1), 1);
        Assert.True((await Finance(port => port.SaveRateAsync(BillingService.ImageResize, rate, token))).Succeeded);
        Assert.True((await Finance(port => port.SaveRateAsync(BillingService.ProductTitle,
            rate with { Unit = PriceUnit.Output, Credits = 5, Trial = false }, token))).Succeeded);
        var store = new Store(workspace, Guid.NewGuid(), "Sample brand", clock.Utc);
        db.Stores.Add(store);
        await db.SaveChangesAsync(token);

        async Task<long> ProjectWithCatalog(int products, int originals)
        {
            var project = new Project(workspace, store.Id, owner.Id, Guid.NewGuid(), "Synthetic project", null, store.Profile, clock.Utc);
            project.SetPreferences(Enhancement.ResizeImages | Enhancement.ImproveTitle, store.Profile);
            project.Confirm(clock.Utc);
            db.Add(project);
            await db.SaveChangesAsync(token);
            var upload = new CatalogUpload { AccountId = workspace, ProjectId = project.Id, Operation = Guid.NewGuid(),
                Name = "sample.zip", Kind = UploadKind.Archive, State = UploadState.Available };
            db.Add(upload);
            await db.SaveChangesAsync(token);
            for (var n = 0; n < products; n++)
            {
                var row = new CatalogProduct { AccountId = workspace, ProjectId = project.Id, Name = "Cotton tote",
                    ValuesJson = """{"Name":"Cotton tote","Description":"Cotton tote"}""" };
                db.Add(row);
                await db.SaveChangesAsync(token);
                for (var i = 0; i < originals; i++)
                {
                    var key = $"ai-test-{Guid.NewGuid():N}";
                    using var image = SyntheticImage();
                    await files.PutAsync(key, image, token);
                    db.Add(new CatalogImage { AccountId = workspace, ProjectId = project.Id, ProductId = row.Id, UploadId = upload.Id,
                        Name = $"{n}-{i}.png", MediaType = "image/png", StorageKey = key, Match = MatchState.Manual, Order = i });
                }
            }
            await db.SaveChangesAsync(token);
            return project.Id;
        }

        async Task<QuoteView> Quote(long project, QuoteRequest input)
        {
            var estimate = await Billing(port => port.EstimateAsync(workspace, project, input, token));
            Assert.Null(estimate.Error);
            Assert.True((await Billing(port => port.AcceptAsync(workspace, project, estimate.Quote!.Reference, token))).Succeeded);
            return estimate.Quote!;
        }

        var mainProject = await ProjectWithCatalog(2, 4);
        var mainQuote = await Quote(mainProject, new([], false, true, 1, true, [BillingService.ImageResize, BillingService.ProductTitle]));
        Assert.Equal(30, mainQuote.Required);
        Assert.Equal("Ai.ProviderUnavailable", (await Merchant(port => port.StartAsync(workspace, mainProject, mainQuote.Reference, token))).Error);

        var imageSettings = new AiProviderSettings("Local image fixture", AiProviderKind.LocalImage, AiContracts.LocalImageModel, true,
            [BillingService.ImageResize], 1, false, 120, 1, 2, 30, "All", null, null, Guid.Empty);
        var images = await Setup(port => port.SaveProviderAsync(null, imageSettings, token));
        Assert.True(images.Success, images.Error);
        var desired = imageSettings with { Name = "Primary text", Kind = AiProviderKind.Ollama, Model = "fixture-offline:1",
            Services = [BillingService.ProductTitle], AllowFallback = true };
        Assert.True((await Setup(port => port.SaveProviderAsync(null, desired, token))).Success);
        Assert.True((await Setup(port => port.SaveProviderAsync(null, desired with
        { Name = "Fallback text", Model = "fixture-local:1", Priority = 2, AllowFallback = false }, token))).Success);
        Assert.Equal("Ai.ExternalDisabled", (await Setup(port => port.SaveProviderAsync(null, desired with
        { Kind = AiProviderKind.Gemini, Model = "fixture-google" }, token))).Error);

        async Task<WorkerCredentials> Worker(string name, bool images, bool text)
        {
            var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
            var registered = await Setup(port => port.SaveWorkerAsync(null, new(name, true, images, text, Guid.Empty), digest, token));
            Assert.True(registered.Success, registered.Error);
            return new(registered.Job!.Value, secret);
        }
        var first = await Worker("Image worker one", true, false);
        var second = await Worker("Image worker two", true, false);
        var textWorker = await Worker("Text worker", false, true);
        var imageHello = new WorkerHello(true, []);
        var textHello = new WorkerHello(false, ["fixture-local:1"]);
        Assert.False(await Queue(port => port.HeartbeatAsync(first with { Secret = new string('0', 64) }, imageHello, token)));
        Assert.True(await Queue(port => port.HeartbeatAsync(first, imageHello, token)));
        Assert.True(await Queue(port => port.HeartbeatAsync(second, imageHello, token)));
        Assert.True(await Queue(port => port.HeartbeatAsync(textWorker, textHello, token)));

        var prompt = await Setup(port => port.SavePromptAsync(BillingService.ProductTitle, "Pinned template for {{ProductName}}", 1, token));
        Assert.True(prompt.Success);
        Assert.Equal("Ai.Conflict", (await Setup(port => port.SavePromptAsync(BillingService.ProductTitle, "Stale {{ProductName}}", 1, token))).Error);
        Assert.True((await Setup(port => port.ActivatePromptAsync(prompt.Id!.Value, token))).Success);
        Assert.Contains("Cotton", await Setup(port => port.PreviewPromptAsync(prompt.Id, BillingService.ProductTitle, "en", token)), StringComparison.OrdinalIgnoreCase);

        var submissions = await Task.WhenAll(Merchant(port => port.StartAsync(workspace, mainProject, mainQuote.Reference, token)),
            Merchant(port => port.StartAsync(workspace, mainProject, mainQuote.Reference, token)));
        Assert.All(submissions, result => Assert.True(result.Success, result.Error));
        var job = submissions[0].Job!.Value;
        Assert.Equal(job, submissions[1].Job);
        Assert.Equal(30, (await Billing(port => port.WalletAsync(workspace, token)))!.Totals!.Reserved);
        Assert.Null(await As<IProcessingOrchestrator, ProcessingJobView?>(outsider.User,
            port => port.ReadAsync(workspace, mainProject, job, 1, token)));
        var before = Assert.Single((await Setup(port => port.PromptsAsync(BillingService.ProductTitle, 1, token)))!, row => row.Version == 1);
        Assert.True((await Setup(port => port.ActivatePromptAsync(before.Id, token))).Success);

        Task<(bool Authorized, WorkerClaim? Claim)> Claim(WorkerCredentials worker, WorkerHello hello, Guid? request = null) =>
            Queue(port => port.ClaimAsync(worker, new(request ?? Guid.NewGuid(), clock.GetUtcNow(), hello), token));
        var nonce = Guid.NewGuid();
        using var web = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing");
            host.ConfigureAppConfiguration((_, configuration) => configuration.AddConfiguration(TestDatabase.Configuration)
                .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Rawnaq"] = runtime.ConnectionString,
                    ["AI:Gemini:Enabled"] = "false" }));
            host.ConfigureServices(registration =>
            {
                registration.RemoveAll<IHostedService>();
                registration.AddSingleton(provider.GetRequiredService<IDataProtectionProvider>());
                registration.AddSingleton(provider.GetRequiredService<GeminiAdapter>());
                registration.AddSingleton(provider.GetRequiredService<ProviderGateway>());
                registration.AddSingleton(provider.GetRequiredService<GeminiHealth>());
                registration.AddSingleton<IFileStorage>(files);
                registration.AddSingleton<TimeProvider>(clock);
            });
        });
        using var http = web.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        using var insecure = web.CreateClient(new WebApplicationFactoryClientOptions
            { BaseAddress = new("http://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        var poll = new WorkerPoll(nonce, clock.GetUtcNow(), imageHello);
        using var anonymous = await http.PostAsJsonAsync("/internal/ai-worker/claim", poll, token);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        foreach (var client in new[] { http, insecure })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", first.Secret);
            client.DefaultRequestHeaders.Add("X-Rawnaq-Worker", first.Id.ToString("D"));
        }
        using var plaintext = await insecure.PostAsJsonAsync("/internal/ai-worker/claim", poll, token);
        Assert.Equal(HttpStatusCode.Unauthorized, plaintext.StatusCode);
        using var authorized = await http.PostAsJsonAsync("/internal/ai-worker/claim", poll, token);
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        Assert.True(authorized.Headers.CacheControl?.NoStore);
        var leased = await authorized.Content.ReadFromJsonAsync<WorkerClaim>(token);
        Assert.NotNull(leased);
        Assert.Equal(leased.Lease, (await Claim(first, imageHello, nonce)).Claim!.Lease);
        Assert.Null(await Queue(port => port.AssetAsync(second, leased.Operation, leased.Lease, token)));
        using var assetRequest = new HttpRequestMessage(HttpMethod.Post, $"/internal/ai-worker/asset/{leased.Operation:D}");
        assetRequest.Headers.Add("X-Rawnaq-Lease", leased.Lease.ToString("D"));
        using var download = await http.SendAsync(assetRequest, token);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.NotEmpty(await download.Content.ReadAsByteArrayAsync(token));

        async Task<HttpResponseMessage> OpenPage(string path, ClaimsPrincipal principal, HttpContent? post = null, string? antiCookie = null)
        {
            var options = web.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(IdentityConstants.ApplicationScheme);
            var proof = new AuthenticationProperties(new Dictionary<string, string?>
            {
                [IdentitySessionEvents.SecretKey] = principal.FindFirstValue("fixture-session"),
                ["rawnaq:mfa"] = principal.HasClaim(IdentityAccess.StaffMfaClaim, "true") ? "1" : "0"
            }) { IssuedUtc = clock.GetUtcNow(), ExpiresUtc = clock.GetUtcNow().AddMinutes(30) };
            using var page = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, path) { Content = post };
            page.Headers.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(new(principal, proof, IdentityConstants.ApplicationScheme))}{antiCookie}");
            using var client = web.CreateClient(new WebApplicationFactoryClientOptions
                { BaseAddress = new("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
            return await client.SendAsync(page, token);
        }

        using var adminPage = await OpenPage("/Admin/AI/providers", admin.User);
        Assert.Equal(HttpStatusCode.OK, adminPage.StatusCode);
        using var csrf = await OpenPage("/Admin/AI/providers?handler=Gemini", admin.User,
            new FormUrlEncodedContent(new Dictionary<string, string> { ["credential"] = googleKey }));
        Assert.Equal(HttpStatusCode.BadRequest, csrf.StatusCode);
        Assert.DoesNotContain(googleKey, await csrf.Content.ReadAsStringAsync(token));
        using var walletPricing = await OpenPage("/Admin/Billing/pricing", admin.User);
        Assert.Equal(HttpStatusCode.OK, walletPricing.StatusCode);
        var processingPage = $"/Account/Projects/{workspace}/{mainProject}/processing";
        using var merchantPage = await OpenPage(processingPage, owner.User);
        Assert.Equal(HttpStatusCode.OK, merchantPage.StatusCode);
        using var deniedPage = await OpenPage(processingPage, outsider.User);
        Assert.Contains(deniedPage.StatusCode, new[] { HttpStatusCode.Redirect, HttpStatusCode.Forbidden, HttpStatusCode.NotFound });

        var membership = db.MerchantMemberships.Where(row => row.AccountId == workspace && row.UserId == owner.Id);
        await membership.ExecuteUpdateAsync(set => set.SetProperty(row => row.IsActive, false), token);
        Assert.Null((await Claim(first, imageHello, nonce)).Claim);
        Assert.Null(await Queue(port => port.AssetAsync(first, leased.Operation, leased.Lease, token)));
        await membership.ExecuteUpdateAsync(set => set.SetProperty(row => row.IsActive, true), token);

        clock.AddSeconds(50);
        Assert.True(await Queue(port => port.HeartbeatAsync(second, imageHello, token)));
        Assert.Equal("Ai.LeaseDenied", (await Queue(port => port.ReportAsync(first, leased.Operation, new(leased.Lease, null, AiFailure.Rejected), null, token))).Error);
        Assert.True((await Merchant(port => port.RetryAsync(workspace, mainProject, job, token))).Success);

        var charges = JsonRead<AiCharge[]>((await db.Set<AiJob>().AsNoTracking().SingleAsync(row => row.Id == job, token)).ChargePlan);
        var failedPaid = false;
        var successes = 0;
        for (var index = 0; index < 12; index++)
        {
            var textLease = (await Claim(textWorker, textHello)).Claim;
            if (textLease is not null)
            {
                Assert.Equal("fixture-local:1", textLease.Model);
                Assert.Contains("Pinned template", textLease.Facts);
                var result = await Queue(port => port.ReportAsync(textWorker, textLease.Operation, new(textLease.Lease, ValidText,
                    InputTokens: 20, OutputTokens: 8, DurationMs: 14), null, token));
                Assert.True(result.Success, result.Error);
                successes++;
            }
            var imageLease = (await Claim(second, imageHello)).Claim;
            if (imageLease is null && textLease is null) break;
            if (imageLease is null) continue;
            if (!failedPaid && charges.Any(row => row.Credits == 10 && row.Operations.Contains(imageLease.Operation)))
            {
                failedPaid = true;
                Assert.True((await Queue(port => port.ReportAsync(second, imageLease.Operation,
                    new(imageLease.Lease, null, AiFailure.InvalidImage), null, token))).Success);
                continue;
            }
            await using var original = (await Queue(port => port.AssetAsync(second, imageLease.Operation, imageLease.Lease, token)))!.Stream;
            using var transformed = new MemoryStream();
            Assert.Null(await new LocalImages().ProcessAsync(original, transformed, imageLease.Service, imageLease.Image!, token));
            transformed.Position = 0;
            Assert.True((await Queue(port => port.ReportAsync(second, imageLease.Operation, new(imageLease.Lease, null, Image: true),
                transformed, token))).Success);
            Assert.True((await Queue(port => port.ReportAsync(second, imageLease.Operation, new(imageLease.Lease, null, Image: true),
                null, token))).Success);
            successes++;
        }

        Assert.True(failedPaid);
        Assert.Equal(9, successes);
        var finished = (await Merchant(port => port.ReadAsync(workspace, mainProject, job, 1, token)))!;
        Assert.Equal(AiJobState.AwaitingReview, finished.State);
        Assert.Equal(20, finished.Credits);
        var wallet = (await Billing(port => port.WalletAsync(workspace, token)))!;
        Assert.Equal(80, wallet.Totals!.Available);
        Assert.Equal(0, wallet.Totals.Reserved);
        Assert.Equal(6, wallet.Trial.UsedImages);
        var usage = await Setup(port => port.UsageAsync(token));
        Assert.NotNull(usage);
        Assert.Equal(20, usage.Sum(row => row.MerchantCredits));
        Assert.Contains(usage, row => row.CostKind == AiCostKind.Unknown && row.ProviderCost is null);
        Assert.Contains((await Setup(port => port.ErrorsAsync(1, token)))!, row => row.Failure == AiFailure.Interrupted);

        var quotaProject = await ProjectWithCatalog(1, 1);
        var quotaQuote = await Quote(quotaProject, new([], false, true, 1, false, [BillingService.ImageResize]));
        var providerRow = Assert.Single((await Setup(port => port.ProvidersAsync(token)))!, row => row.Id == images.Id);
        Assert.True((await Setup(port => port.SaveProviderAsync(providerRow.Id, providerRow.Settings with { DailyLimit = 1 }, token))).Success);
        var waiting = await Merchant(port => port.StartAsync(workspace, quotaProject, quotaQuote.Reference, token));
        Assert.True(waiting.Success, waiting.Error);
        Assert.Null((await Claim(first, imageHello)).Claim);
        var quota = (await Merchant(port => port.ReadAsync(workspace, quotaProject, waiting.Job, 1, token)))!;
        Assert.Equal(AiFailure.Quota, Assert.Single(quota.Operations).Error);
        Assert.True((await Merchant(port => port.CancelAsync(workspace, quotaProject, waiting.Job!.Value, token))).Success);
        Assert.Equal(0, (await Billing(port => port.WalletAsync(workspace, token)))!.Totals!.Reserved);

        // Explicit local-only extension of the isolated database fixture. No external services.
        if (Environment.GetEnvironmentVariable("RAWNAQ_TEST_SEGMENTATION") is { Length: > 0 } local)
        {
            Task<T> Catalog<T>(Func<IProjects, Task<T>> action) => As(owner.User, action);
            var created = await Catalog(x => x.SaveAsync(workspace, null, Guid.NewGuid(), new(store.Id, "Photo test", null), token));
            Assert.Null(created.Error);
            var target = created.Id!.Value;
            async Task<Guid> Revision() => (await Catalog(x => x.ReadAsync(workspace, target, token)))!.Version;
            var rev = await Revision();
            Assert.Null((await Catalog(x => x.PreferencesAsync(workspace, target, rev, Enhancement.RemoveBackground, store.Profile, token))).Error);
            using var csv = new MemoryStream("SKU,Product name,Price\nCAM123,Camera,50\n"u8.ToArray());
            var sheet = await Catalog(x => x.UploadAsync(workspace, target, Guid.NewGuid(), "catalog.csv", csv, null, token));
            Assert.Null(sheet.Error);
            var mapping = await Catalog(x => x.PreviewAsync(workspace, target, sheet.Id!.Value, null, token));
            rev = await Revision();
            Assert.Null((await Catalog(x => x.MapAsync(workspace, target, sheet.Id!.Value, rev, 0, mapping!.Mapping, token))).Error);
            using var photo = File.OpenRead(Path.Combine(local, "samples", "1526170375885-4d8ecf77b99f.jpg"));
            Assert.Null((await Catalog(x => x.UploadAsync(workspace, target, Guid.NewGuid(), "CAM123.jpg", photo, null, token))).Error);
            rev = await Revision();
            Assert.Null((await Catalog(x => x.MatchAsync(workspace, target, rev, token))).Error);
            rev = await Revision();
            Assert.Null((await Catalog(x => x.ConfirmAsync(workspace, target, rev, token))).Error);
            var prices = await Finance(x => x.RatesAsync(BillingService.BackgroundRemoval, 1, token));
            var latest = prices!.Items.Max(x => x.Version);
            var priced = await Finance(x => x.SaveRateAsync(BillingService.BackgroundRemoval,
                rate with { ExpectedVersion = latest, EffectiveUtc = clock.Utc }, token));
            Assert.True(priced.Succeeded, priced.Error);
            var accepted = await Quote(target, new([], false, true, 1, true, [BillingService.BackgroundRemoval]));
            Assert.Equal(0, accepted.Required);
            var route = imageSettings with { Name = "CPU", Model = AiContracts.SegmentationModel, Environment = "Testing",
                Concurrency = 1, TimeoutSeconds = 240, Services = [BillingService.BackgroundRemoval] };
            Assert.True((await Setup(x => x.SaveProviderAsync(null, route, token))).Success);
            var hello = new WorkerHello(true, [], AiContracts.SegmentationModel);
            using var pulse = await http.PostAsJsonAsync("/internal/ai-worker/heartbeat", hello, token);
            Assert.Equal(HttpStatusCode.NoContent, pulse.StatusCode);
            var start = await Merchant(x => x.StartAsync(workspace, target, accepted.Reference, token));
            Assert.True(start.Success, start.Error);
            Assert.Null((await Claim(second, imageHello)).Claim);
            var request = new WorkerPoll(Guid.NewGuid(), clock.GetUtcNow(), hello, workspace, target);
            const string path = "/internal/ai-worker/claim-selected";
            using var wrong = await http.PostAsJsonAsync(path, request with { Project = mainProject }, token);
            Assert.Equal(HttpStatusCode.NoContent, wrong.StatusCode);
            using var claimResponse = await http.PostAsJsonAsync(path, request, token);
            claimResponse.EnsureSuccessStatusCode();
            var task = (await claimResponse.Content.ReadFromJsonAsync<WorkerClaim>(token))!;
            using var replay = await http.PostAsJsonAsync(path, request with { Workspace = otherWorkspace.Id }, token);
            Assert.Equal(HttpStatusCode.NoContent, replay.StatusCode);
            using var fetch = new HttpRequestMessage(HttpMethod.Post, $"/internal/ai-worker/asset/{task.Operation:D}");
            fetch.Headers.Add("X-Rawnaq-Lease", task.Lease.ToString());
            using var asset = await http.SendAsync(fetch, token);
            asset.EnsureSuccessStatusCode();
            using var raw = new MemoryStream(await asset.Content.ReadAsByteArrayAsync(token));
            using var output = new MemoryStream();
            using var engine = new Segmentation(Path.Combine(local, "venv", "Scripts", "python.exe"), Path.Combine(local, "inference.py"));
            using var renew = await http.PostAsJsonAsync($"/internal/ai-worker/renew/{task.Operation:D}", new WorkerTicket(task.Lease), token);
            Assert.Equal(HttpStatusCode.NoContent, renew.StatusCode);
            Assert.Null(await engine.ProcessAsync(raw, output, task.Service, task.Image!, token));
            using var upload = new HttpRequestMessage(HttpMethod.Post, $"/internal/ai-worker/report/{task.Operation:D}");
            upload.Headers.Add("X-Rawnaq-Lease", task.Lease.ToString());
            upload.Content = new ByteArrayContent(output.ToArray());
            upload.Content.Headers.ContentType = new("application/octet-stream");
            using var saved = await http.SendAsync(upload, token);
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
            Assert.Equal(AiJobState.AwaitingReview, (await Merchant(x => x.ReadAsync(workspace, target, start.Job, 1, token)))!.State);
            var file = await Merchant(x => x.ResultAsync(workspace, target, task.Operation, token));
            Assert.NotNull(file);
            using var delivered = new MemoryStream();
            await file.Stream.CopyToAsync(delivered, token);
            Assert.Equal(output.ToArray(), delivered.ToArray());
            Assert.Null(await Merchant(x => x.ResultAsync(otherWorkspace.Id, target, task.Operation, token)));
            var after = (await Billing(x => x.WalletAsync(workspace, token)))!;
            Assert.Equal(7, after.Trial.UsedImages);
            Assert.Equal(0, after.Totals!.Reserved);
            Assert.Equal(80, after.Totals.Available);
        }

        var workerRecord = Assert.Single((await Setup(port => port.WorkersAsync(token)))!, row => row.Id == first.Id);
        Assert.True((await Setup(port => port.SaveWorkerAsync(first.Id, workerRecord.Settings with { Active = false }, null, token))).Success);
        Assert.False((await Claim(first, imageHello)).Authorized);

        var assets = db.Set<AiOperation>().AsNoTracking().Where(row => row.JobId == job && row.ResultKey != null);
        var notices = db.Set<AiAssetNotice>().AsNoTracking().Where(row => row.JobId == job);
        await db.Set<AiJob>().Where(row => row.Id == job)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.EndedUtc, clock.Utc.AddDays(-31)), token);

        Task<int> Cleanup() => As<IProcessingMaintenance, int>(null, port => port.CleanupAsync(token));
        Assert.Equal(0, await Cleanup());
        var weekNotice = Assert.Single(await notices.ToListAsync(token));
        Assert.Equal(7, weekNotice.Days);
        Assert.Null(weekNotice.SentUtc);
        Assert.Equal(7, await assets.CountAsync(token));

        await notices.Where(row => row.Days == 7)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.SentUtc, clock.Utc.AddDays(-7)), token);
        Assert.Equal(0, await Cleanup());
        Assert.Null((await notices.SingleAsync(row => row.Days == 1, token)).SentUtc);
        await notices.Where(row => row.Days == 1)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.SentUtc, clock.Utc.AddDays(-1)), token);
        Assert.Equal(7, await Cleanup());
        Assert.Empty(await assets.ToListAsync(token));
        Assert.Equal(80, (await Billing(port => port.WalletAsync(workspace, token)))!.Totals!.Available);

        var trialBeforeGoogle = (await Billing(port => port.WalletAsync(workspace, token)))!.Trial;
        var paused = await Worker("Monitor only", true, false);
        var cpu = new WorkerHello(true, [], AiContracts.SegmentationModel);
        Assert.True(await Queue(port => port.HeartbeatAsync(paused, cpu, token)));
        Assert.False((await Setup(port => port.WorkersAsync(token)))!.Single(w => w.Id == paused.Id).ImageReady);
        Assert.True((await Queue(port => port.ClaimAsync(paused, new(Guid.NewGuid(), clock.GetUtcNow(), cpu, workspace, mainProject), token))).Authorized);
        Assert.True((await Setup(port => port.WorkersAsync(token)))!.Single(w => w.Id == paused.Id).ImageReady);
        Task<T> Dashboard<T>(Func<IAiDashboard, Task<T>> action) => As(admin.User, action);
        async Task<AiDashboard> State() => (await Dashboard(port => port.DashboardAsync(token)))!;
        async Task<GeminiView> Google() => Assert.Single((await State()).Providers);
        Task<bool> Dispatch() => As<ProcessingService, bool>(null, port => port.DispatchAsync(token));
        Assert.Null(await As<IAiDashboard, AiDashboard?>(owner.User, port => port.DashboardAsync(token)));
        using var providerForm = await OpenPage("/Admin/AI/providers?culture=en", admin.User);
        var markup = await providerForm.Content.ReadAsStringAsync(token);
        Assert.Contains("name=\"credential\"", markup);
        var antiToken = System.Text.RegularExpressions.Regex.Match(markup, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var cookies = string.Concat(providerForm.Headers.GetValues("Set-Cookie").Select(c => "; " + c.Split(';')[0]));
        foreach (var confirmed in new[] { false, true })
        {
            using var saved = await OpenPage("/Admin/AI/providers?handler=Gemini", admin.User,
                new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = antiToken, ["credential"] = googleKey,
                    ["displayName"] = "Test provider", ["target"] = "Testing", ["dailyLimit"] = "25",
                    ["project"] = "project-fixture", ["confirmed"] = confirmed.ToString()
                }), cookies);
            var html = await saved.Content.ReadAsStringAsync(token);
            Assert.DoesNotContain(googleKey, html);
            Assert.DoesNotContain(googleKey, saved.Headers.ToString());
            Assert.Equal(confirmed ? HttpStatusCode.Redirect : HttpStatusCode.OK, saved.StatusCode);
            if (!confirmed) Assert.Contains("Test provider", html);
        }
        var draft = await Google();
        var reader = await Actor(null, PlatformAccess.Operations);
        var readOnly = await As<IAiDashboard, AiDashboard?>(reader.User, port => port.DashboardAsync(token));
        Assert.NotNull(readOnly);
        Assert.DoesNotContain(googleKey, System.Text.Json.JsonSerializer.Serialize(readOnly));
        Assert.Equal("Ai.Reverify", (await As<IAiDashboard, AiResult>(reader.User,
            port => port.CredentialAsync(draft.Id, draft.Version, "revoke", token))).Error);
        Assert.False(draft.Active);
        Assert.DoesNotContain(googleKey, System.Text.Json.JsonSerializer.Serialize(draft));
        Assert.DoesNotContain(googleKey, (await db.Set<AiProviderRecord>().AsNoTracking().SingleAsync(r => r.Id == draft.Id, token)).Settings);
        async Task<string?> ReopenAsync(bool wrongRing)
        {
            var restart = new ServiceCollection();
            foreach (var descriptor in services) ((IServiceCollection)restart).Add(descriptor);
            if (wrongRing) restart.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            await using var fresh = restart.BuildServiceProvider();
            await using var scope = fresh.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = admin.User };
            try
            {
                var view = await scope.ServiceProvider.GetRequiredService<IAiDashboard>().DashboardAsync(token);
                return Assert.Single(view!.Providers).Problem;
            }
            finally { context.HttpContext = null; }
        }
        Assert.Equal("Ai.KeyLocked", await ReopenAsync(true));
        Assert.Equal("Ai.Stale", await ReopenAsync(false));
        var edits = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Dashboard(port =>
            port.SaveGeminiAsync(draft.Id, draft.Version, draft.Name, draft.Project, "Testing", 25, "", false, token))));
        Assert.Single(edits, e => e.Success);
        Assert.Single(edits, e => e.Error == "Ai.Conflict");
        draft = await Google();
        Assert.True((await Dashboard(port => port.RefreshAsync(draft.Id, draft.Version, token))).Success);
        draft = await Google();
        Assert.Equal(2, draft.Catalog.Length);
        Assert.Equal("Ai.ExecutorOffline", (await Dashboard(port => port.TestAsync(draft.Id, draft.Version, draft.Catalog[0].Id, true, token))).Error);
        Assert.False(await Dispatch());
        Assert.Equal("Ai.FreeRequired", (await Dashboard(port => port.TestAsync(draft.Id, draft.Version, draft.Catalog[0].Id, false, token))).Error);
        Assert.Empty(invocations);
        async Task<HttpResponseMessage> SubmitBasic() => await OpenPage($"/Admin/AI/models?id={draft.Id}&culture=ar&handler=TestModel", admin.User,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = antiToken, ["model"] = draft.Catalog[0].Id, ["basic"] = "true",
                ["confirmed"] = "true", ["version"] = draft.Version.ToString()
            }), cookies);
        using var basic = await SubmitBasic();
        Assert.Equal(HttpStatusCode.Redirect, basic.StatusCode);
        using var duplicate = await SubmitBasic();
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);
        Assert.Single(invocations);
        var plain = Assert.Single((await Google()).Checks);
        Assert.True(plain.Details!.Basic);
        Assert.Equal(200, plain.Details.HttpStatus);
        Assert.Equal(AiFailure.None, plain.Outcome);
        Assert.DoesNotContain((await State()).Routes.SelectMany(r => r.Choices), c => c.External);
        foreach (var candidate in draft.Catalog)
        {
            var current = await Google();
            Assert.True((await Dashboard(port => port.TestAsync(current.Id, current.Version, candidate.Id, true, token))).Success);
        }
        Assert.Equal(80, (await Billing(port => port.WalletAsync(workspace, token)))!.Totals!.Available);
        Assert.Equal(2, (await Google()).Checks.Count(c => c.Details?.Basic != true && c.Outcome == AiFailure.None));
        foreach (var panel in new[] { "models", "routing", "providers" })
        {
            using var view = await OpenPage($"/Admin/AI/{panel}?id={draft.Id}&culture=ar", admin.User);
            Assert.Equal(HttpStatusCode.OK, view.StatusCode);
            Assert.DoesNotContain(googleKey, await view.Content.ReadAsStringAsync(token));
        }
        async Task Assign(string model)
        {
            var board = await State();
            var change = board.Routes.Where(r => (int)r.Service >= 8).Select(r =>
                new RouteEdit(r.Service, r.Choices.Single(c => c.External && c.Label.EndsWith(model, StringComparison.Ordinal)).Value)).ToArray();
            Assert.Equal(9, change.Length);
            var result = await Dashboard(port => port.ApplyAsync(board.Revision, change, false, true, token));
            Assert.True(result.Success, result.Error);
            Assert.Equal("Ai.Conflict", (await Dashboard(port => port.ApplyAsync(board.Revision, change, false, true, token))).Error);
        }
        async Task<Guid> QueueText()
        {
            var project = await ProjectWithCatalog(1, 0);
            var quote = await Quote(project, new([], false, true, 1, false, [BillingService.ProductTitle]));
            Assert.Equal("Ai.PublicRequired", (await Merchant(port => port.StartAsync(workspace, project, quote.Reference, token))).Error);
            var before = await Merchant(port => port.ReadinessAsync(workspace, project, quote.Reference, token));
            Assert.NotNull(before!.ConsentRevision);
            Assert.Equal("Ai.PublicRequired", (await Merchant(port => port.StartPublicAsync(workspace, project, quote.Reference, true, token, "obsolete"))).Error);
            var run = await Merchant(port => port.StartPublicAsync(workspace, project, quote.Reference, true, token, before.ConsentRevision));
            Assert.True(run.Success, run.Error);
            return run.Job!.Value;
        }
        var initial = await State();
        var targetModel = initial.Routes.First(r => r.Service == BillingService.ProductTitle).Choices.Single(c =>
            c.External && c.Label.EndsWith("fixture-a", StringComparison.Ordinal)).Value;
        async Task<HttpResponseMessage> RoutePost(string handler, Dictionary<string, string> input)
        {
            input.Add("__RequestVerificationToken", antiToken);
            return await OpenPage("/Admin/AI/routing?handler=" + handler, admin.User, new FormUrlEncodedContent(input), cookies);
        }
        using var preview = await RoutePost("PreviewRoutes", new() { ["revision"] = initial.Revision, ["bulk"] = targetModel,
            ["route16"] = "keep" });
        var previewHtml = await preview.Content.ReadAsStringAsync(token);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.DoesNotContain(googleKey, previewHtml);
        var proposal = System.Text.RegularExpressions.Regex.Match(previewHtml, "name=\"proposal\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(proposal);
        using var invalid = await RoutePost("ApplyRoutes", new() { ["proposal"] = proposal + "x", ["confirmed"] = "true" });
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        Assert.Equal(initial.Revision, (await State()).Revision);
        using var activated = await RoutePost("ApplyRoutes", new() { ["proposal"] = proposal, ["confirmed"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, activated.StatusCode);
        Assert.Equal(8, (await State()).Routes.Count(r => r.Selection == targetModel));
        var lastRoute = await State();
        Assert.True((await Dashboard(port => port.ApplyAsync(lastRoute.Revision,
            [new(BillingService.ProductAttributes, targetModel)], false, true, token))).Success);
        Assert.Equal(9, (await State()).Routes.Count(r => r.Selection == targetModel));
        Assert.Null(await ReopenAsync(false));
        var originalRun = await QueueText();
        await Assign("fixture-b");
        writeFault.Armed = true;
        Assert.True(await Dispatch());
        Assert.False(writeFault.Armed);
        Assert.EndsWith("fixture-a:generateContent", invocations.Last());
        var originalOp = await db.Set<AiOperation>().AsNoTracking().SingleAsync(o => o.JobId == originalRun, token);
        Assert.DoesNotContain(googleKey, originalOp.Snapshot);
        Assert.DoesNotContain("Ciphertext", originalOp.Snapshot);
        Assert.Equal(AiOperationState.Succeeded, originalOp.State);
        await QueueText();
        Assert.True(await Dispatch());
        Assert.EndsWith("fixture-b:generateContent", invocations.Last());
        var prior = await State();
        var undo = prior.Routes.Where(r => r.Previous != null).Select(r => new RouteEdit(r.Service, r.Previous!)).ToArray();
        Assert.True((await Dashboard(port => port.ApplyAsync(prior.Revision, undo, true, true, token))).Success);
        var live = await Google();
        Assert.True((await Dashboard(port => port.SaveGeminiAsync(live.Id, live.Version, live.Name, live.Project, "Testing",
            25, Guid.NewGuid().ToString(), true, token))).Success);
        var replacement = await Google();
        Assert.Equal("Ai.PlaygroundLimit", (await Dashboard(port => port.RefreshAsync(live.Id, replacement.Version, token))).Error);
        // Include the new basic generation in the six-request rolling window.
        clock.AddSeconds(61);
        Assert.False(await Dispatch());
        Assert.Equal("Ai.Failure.InvalidKey", (await Dashboard(port => port.RefreshAsync(live.Id, replacement.Version, token))).Error);
        await QueueText();
        responseStatus = HttpStatusCode.ServiceUnavailable;
        Assert.True(await Dispatch());
        Assert.EndsWith("fixture-a:generateContent", invocations.Last());
        Assert.False(await Dispatch());
        await QueueText();
        live = await Google();
        Assert.True((await Dashboard(port => port.CredentialAsync(live.Id, live.Version, "pause", token))).Success);
        Assert.False(await Dispatch());
        live = await Google();
        Assert.True((await Dashboard(port => port.CredentialAsync(live.Id, live.Version, "resume", token))).Success);
        await QueueText();
        live = await Google();
        Assert.True((await Dashboard(port => port.CredentialAsync(live.Id, live.Version, "revoke", token))).Success);
        Assert.False(await Dispatch());
        Assert.Equal(6, invocations.Count);
        var revoked = await State();
        Assert.False(revoked.CanRollBack);
        var restore = revoked.Routes.Where(r => r.Previous != null).Select(r => new RouteEdit(r.Service, r.Previous!)).ToArray();
        Assert.Equal("Ai.TestRequired", (await Dashboard(port => port.ApplyAsync(revoked.Revision, restore, true, true, token))).Error);
        clock.AddSeconds(65);
        Assert.False(await Dispatch());
        live = await Google();
        googleKey = Guid.NewGuid().ToString("N");
        Assert.True((await Dashboard(port => port.SaveGeminiAsync(live.Id, live.Version, live.Name, live.Project, "Testing",
            25, googleKey, true, token))).Success);
        var renewed = await Google();
        Assert.True((await Dashboard(port => port.RefreshAsync(live.Id, renewed.Version, token))).Success);
        responseStatus = HttpStatusCode.OK;
        renewed = await Google();
        Assert.True((await Dashboard(port => port.TestAsync(live.Id, renewed.Version, "gemini-fixture-a", true, token))).Success);
        await Assign("fixture-a");
        var limited = await QueueText();
        responseStatus = HttpStatusCode.TooManyRequests;
        Assert.True(await Dispatch());
        Assert.False(await Dispatch());
        clock.AddSeconds(61);
        Assert.True(await Dispatch());
        Assert.False(await Dispatch());
        var rejected = await db.Set<AiOperation>().AsNoTracking().SingleAsync(o => o.JobId == limited, token);
        Assert.Equal(AiOperationState.Failed, rejected.State);
        Assert.Equal(2, rejected.Attempts);
        Assert.Equal(AiFailure.Quota, rejected.Error);
        modelVersion = "v2";
        renewed = await Google();
        Assert.True((await Dashboard(port => port.RefreshAsync(live.Id, renewed.Version, token))).Success);
        Assert.Empty((await Google()).Checks);
        Assert.DoesNotContain((await State()).Routes.SelectMany(r => r.Choices), c => c.External);
        var finalWallet = (await Billing(port => port.WalletAsync(workspace, token)))!;
        Assert.Equal(70, finalWallet.Totals!.Available);
        Assert.Equal(0, finalWallet.Totals.Reserved);
        Assert.Equal(trialBeforeGoogle, finalWallet.Trial);
        clock.AddSeconds(62);
        Assert.False(await Dispatch());
        async Task<long> NewExternal(AiProviderKind kind)
        {
            var settings = MultiProviderTests.Settings(kind);
            var secret = Guid.NewGuid().ToString("N");
            var created = await Dashboard(d => d.ConfigureAsync(null, settings, null, secret, true, token));
            Assert.True(created.Success, created.Error);
            var id = created.Id!.Value;
            var config = (await State()).Providers.Single(r => r.Id == id);
            Assert.False(config.Active);
            Assert.DoesNotContain(secret, (await db.Set<AiProviderRecord>().AsNoTracking().SingleAsync(r => r.Id == id, token)).Settings);
            Assert.True((await Dashboard(d => d.RefreshAsync(id, config.Version, token))).Success);
            config = (await State()).Providers.Single(r => r.Id == id);
            var probes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Dashboard(d =>
                d.TestAsync(id, config.Version, settings.Model, true, token))));
            Assert.Single(probes, p => p.Success);
            Assert.Single(probes, p => p.Error == "Ai.Conflict");
            return id;
        }
        var primary = await NewExternal(AiProviderKind.OpenAI);
        var secondary = await NewExternal(AiProviderKind.Groq);
        var board2 = await State();
        var choices2 = board2.Routes.Single(r => r.Service == BillingService.ProductTitle).Choices;
        string Pinned(long id) => choices2.Single(c => c.Value.StartsWith($"{id}/", StringComparison.Ordinal)).Value;
        var pair = Pinned(primary) + "|" + Pinned(secondary);
        Assert.Equal("Ai.RouteInvalid", (await Dashboard(d => d.ApplyAsync(board2.Revision,
            [new(BillingService.ProductTitle, Pinned(primary) + "|" + Pinned(primary))], false, true, token))).Error);
        Assert.True((await Dashboard(d => d.ApplyAsync(board2.Revision, [new(BillingService.ProductTitle, pair)], false, true, token))).Success);
        rejectPrimary = true;
        var chosen = await QueueText();
        Assert.True(await Dispatch());
        Assert.True(await Dispatch());
        var resultRow = await db.Set<AiOperation>().AsNoTracking().SingleAsync(o => o.JobId == chosen, token);
        Assert.Equal(AiOperationState.Succeeded, resultRow.State);
        Assert.Equal(secondary, resultRow.ProviderId);
        var trace = await db.Set<AiAttempt>().AsNoTracking().Where(a => a.OperationId == resultRow.Id).ToArrayAsync(token);
        Assert.Equal(2, trace.Length);
        Assert.Equal(0, trace.Single(a => a.ProviderId == primary).MerchantCredits);
        Assert.Equal(5, trace.Single(a => a.ProviderId == secondary).MerchantCredits);
        Assert.Equal(4, remoteCalls);
        var refused = Assert.Single((await Setup(d => d.ErrorsAsync(1, token, primary)))!, e => e.Operation == resultRow.Id);
        Assert.Equal(primary, refused.Provider);
        Assert.Equal(AiFailure.Quota, refused.Failure);
        Assert.True(await db.AuditLog.AnyAsync(l => l.Action == "AiFallbackTo" && l.TargetId == secondary, token));
        var meter = await Dashboard(d => d.ReportAsync(secondary, 1, null, true, token));
        Assert.Equal(2, meter!.Requests.Length);
        Assert.All(meter.Requests, r => Assert.Equal(1m, r.Estimate));
        var currentSettings = (await Setup(d => d.ProvidersAsync(token)))!.Single(v => v.Id == secondary).Settings;
        var sampleRequest = new PlaygroundInput([], BillingService.ProductTitle, null, "en", null, null, null, true,
            null, [Pinned(secondary)]);
        Assert.Equal("Ai.PublicSample", (await Setup(p => p.PlaygroundAsync(sampleRequest, null, token))).Result.Error);
        var queued = await Setup(p => p.PlaygroundAsync(sampleRequest with { Consent = true }, null, token));
        Assert.True(queued.Result.Success, queued.Result.Error);
        Assert.True(await Dispatch());
        var comparison = await Setup(p => p.JobAsync(queued.Result.Job!.Value, 1, token));
        Assert.Equal(AiContracts.SyntheticName, Assert.Single(comparison!.Operations).Text!.Text);
        Assert.Equal(0, comparison.Credits);
        Assert.False(await Dispatch());
        Assert.Equal(5, remoteCalls);
        var capped = currentSettings with { Policy = currentSettings.Policy with { DailyBudget = 3 } };
        Assert.True((await Dashboard(d => d.ConfigureAsync(secondary, capped, null, null, false, token))).Success);
        var limitedSettings = (await State()).Providers.Single(v => v.Id == secondary);
        Assert.Equal("Ai.PlaygroundLimit", (await Dashboard(d => d.TestAsync(secondary, limitedSettings.Version, capped.Model, true, token))).Error);
        clock.AddSeconds(61);
        Assert.False(await Dispatch());
        Assert.Equal("Ai.Reverify", (await Dashboard(d => d.TestAsync(secondary, limitedSettings.Version, capped.Model, true, token))).Error);
        var adminSession = await db.AccountSessions.Where(s => s.UserId == admin.Id).Select(s => s.Id).SingleAsync(token);
        await db.PlatformSessionVerifications.Where(s => s.SessionId == adminSession)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.VerifiedAtUtc, clock.Utc), token);
        Assert.Equal("Ai.Limited", (await Dashboard(d => d.TestAsync(secondary, limitedSettings.Version, capped.Model, true, token))).Error);
        Assert.Equal(5, remoteCalls);
        foreach (var language in new[] { "ar", "en" })
        foreach (var section in new[] { "providers", "models", "usage", "playground", "routing" })
        {
            using var page = await OpenPage($"/Admin/AI/{section}?culture={language}&id={primary}", admin.User);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        }
        var dashboardKey = Guid.NewGuid().ToString("N");
        var formSettings = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = antiToken, ["credential"] = dashboardKey,
            ["kind"] = "Claude", ["displayName"] = "Private tests", ["target"] = "Testing",
            ["services"] = "ProductTitle", ["timeout"] = "30", ["dailyLimit"] = "25",
            ["rpm"] = "6", ["concurrency"] = "1", ["confirmed"] = "true"
        };
        using var createdProvider = await OpenPage("/Admin/AI/providers?handler=Configure", admin.User,
            new FormUrlEncodedContent(formSettings), cookies);
        Assert.Equal(HttpStatusCode.Redirect, createdProvider.StatusCode);
        var createdDoc = (await State()).Providers.Single(v => v.Name == "Private tests");
        Assert.False(createdDoc.Active);
        Assert.DoesNotContain(dashboardKey, System.Text.Json.JsonSerializer.Serialize(await State()));
        Assert.Equal("Ai.Reverify", (await As<IAiDashboard, AiResult>(reader.User, port =>
            port.CredentialAsync(createdDoc.Id, createdDoc.Version, "archive", token))).Error);
        Assert.True((await Dashboard(d => d.CredentialAsync(createdDoc.Id, createdDoc.Version, "archive", token))).Success);
        createdDoc = (await State()).Providers.Single(v => v.Name == "Private tests");
        Assert.True((await Dashboard(d => d.CredentialAsync(createdDoc.Id, createdDoc.Version, "delete", token))).Success);
        Assert.DoesNotContain((await State()).Providers, v => v.Name == "Private tests");
        clock.AddSeconds(1200);
        Assert.Equal("Ai.Reverify", (await Dashboard(port => port.CredentialAsync(live.Id, live.Version, "resume", token))).Error);
    }

    private sealed class TestRing : IDisposable
    {
        internal DirectoryInfo Directory { get; } = System.IO.Directory.CreateTempSubdirectory("rawnaq-gemini-test-");
        public void Dispose() => Directory.Delete(recursive: true);
    }

    private sealed class FailOneResultWrite : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && eventData.Context!.ChangeTracker.Entries<AiOperation>().Any(e =>
                e.State == EntityState.Modified && e.Entity.State == AiOperationState.Succeeded))
            {
                Armed = false;
                throw new DbUpdateException("Synthetic result write interruption");
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private static T JsonRead<T>(string value) => System.Text.Json.JsonSerializer.Deserialize<T>(value)!;

    private static async Task<byte[]> ReadBytes(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, token);
        return buffer.ToArray();
    }

    private static MemoryStream SyntheticImage()
    {
        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.Red };
        canvas.Clear(SKColors.White);
        canvas.DrawRect(16, 14, 32, 36, paint);
        canvas.Flush();
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return new(image.ToArray(), writable: false);
    }

    private sealed class Clock(DateTimeOffset time) : TimeProvider
    {
        public DateTime Utc => time.UtcDateTime;
        public override DateTimeOffset GetUtcNow() => time;
        internal void AddSeconds(int seconds) => time = time.AddSeconds(seconds);
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Rawnaq";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class DummyEmail : IEmailService
    {
        public bool IsAvailable => false;
        public Task<bool> SendVerificationAsync(VerificationEmail message, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class SyntheticStorage : IFileStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> data = new();
        public async Task PutAsync(string key, Stream source, CancellationToken cancellationToken) => data[key] =
            await ReadBytes(source, cancellationToken);
        public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(data.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, writable: false) : null);
        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            data.TryRemove(key, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class SyntheticAuthentication : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) => Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(context.User,
                new AuthenticationProperties(new Dictionary<string, string?> { [IdentitySessionEvents.SecretKey] =
                    context.User.FindFirstValue("fixture-session") }), scheme ?? IdentityConstants.ApplicationScheme)));
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
