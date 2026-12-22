using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Storage;
using Rawnaq.Domain.Accounts;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using Rawnaq.Infrastructure;
using Rawnaq.Infrastructure.Accounts;
using Rawnaq.Infrastructure.Persistence;
using Rawnaq.Infrastructure.Projects;
using Rawnaq.Web.Pages.Account.Projects;
using Rawnaq.Web.Presentation;
using SkiaSharp;

namespace Rawnaq.IntegrationTests;

[Collection("IsolatedMySql")]
public sealed class ProjectCatalogTests
{
    public static bool HasIsolatedConnections => RegistrationDatabaseTests.HasIsolatedConnections;
    private static readonly IntakeLimits Limits = new(new ConfigurationBuilder().Build());

    [Theory]
    [InlineData(ProjectStatus.Draft, ProjectStep.Information, true, 0, 0, ProjectStep.Information)]
    [InlineData(ProjectStatus.Draft, ProjectStep.Preferences, true, 0, 0, ProjectStep.Preferences)]
    [InlineData(ProjectStatus.Draft, ProjectStep.Upload, true, 0, 0, ProjectStep.Upload)]
    [InlineData(ProjectStatus.MappingRequired, ProjectStep.Mapping, true, 0, 0, ProjectStep.Mapping)]
    [InlineData(ProjectStatus.Importing, ProjectStep.Mapping, true, 0, 1, ProjectStep.Mapping)]
    [InlineData(ProjectStatus.Importing, ProjectStep.Review, true, 1, 0, ProjectStep.Review)]
    [InlineData(ProjectStatus.Importing, ProjectStep.Review, true, 0, 0, ProjectStep.Upload)]
    [InlineData(ProjectStatus.Archived, ProjectStep.Mapping, true, 0, 0, null)]
    [InlineData(ProjectStatus.ReadyForProcessing, ProjectStep.Review, true, 1, 0, null)]
    [InlineData(ProjectStatus.Draft, ProjectStep.Preferences, false, 0, 0, null)]
    public void Resume_selects_the_saved_stage_for_editors_with_incomplete_projects(ProjectStatus status, ProjectStep step,
        bool edit, int products, int images, ProjectStep? expected)
    {
        var project = new ProjectRow(1, 2, "Shop", "Catalog", status, step, products, images, DateTime.UnixEpoch, DateTime.UnixEpoch);
        Assert.Equal(expected, ProjectJourney.ResumeStep(project, new(edit, ManageStores: false)));
    }

    [Fact]
    public void Maps_bilingual_headers_without_reusing_fields_and_groups_numbered_images()
    {
        var suggestions = CatalogRules.Suggest(["رمز المنتج", "اسم المنتج", "Product name", "السعر", "Image Src"]);
        Assert.Equal(ProductField.Sku, suggestions[0]);
        Assert.Equal(ProductField.Name, suggestions[1]);
        Assert.False(suggestions.ContainsKey(2));
        Assert.Equal(ProductField.Price, suggestions[3]);
        Assert.Equal(ProductField.ImageReferences, suggestions[4]);
        var keys = CatalogRules.ProductKeys(new Dictionary<ProductField, string>
        {
            [ProductField.Sku] = "PERF-100", [ProductField.Name] = "عِطر الورد", [ProductField.ImageReferences] = "studio/main.jpg"
        }).ToHashSet();
        Assert.Single(CatalogRules.ImageKeys("perf-100.jpg")[0], keys.Contains);
        Assert.Single(CatalogRules.ImageKeys("PERF-100-2.webp")[1], keys.Contains);
        Assert.Single(CatalogRules.ImageKeys("studio/main.jpg")[0], keys.Contains);
        Assert.Single(CatalogRules.ImageKeys("عطر الورد.png")[0], keys.Contains);
    }

    [Fact]
    public void Csv_preserves_quoted_bilingual_text_and_rejects_malformed_input()
    {
        var token = TestContext.Current.CancellationToken;
        using var file = Csv("SKU;اسم المنتج;Description\r\n001;عطر;\"Line one;\r\n\"\"two\"\"\"\r\n");
        using var catalog = new CatalogReader(file, "sample.csv", Limits);
        var rows = catalog.Rows(0, token).ToArray();
        Assert.Equal(new[] { "001", "عطر", "Line one;\r\n\"two\"" }, rows[1].Cells);

        using var broken = Csv("name\n\"unterminated");
        using var brokenCatalog = new CatalogReader(broken, "sample.csv", Limits);
        Assert.Throws<IntakeException>(() => brokenCatalog.Rows(0, token).ToList());
    }

    [Fact]
    public void Workbook_reader_keeps_inert_formula_text_and_reads_shared_strings()
    {
        var token = TestContext.Current.CancellationToken;
        using var example = new MemoryStream();
        using (var archive = new ZipArchive(example, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddText(archive, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                </Types>
                """);
            AddText(archive, "xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="منتجات" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            AddText(archive, "xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            AddText(archive, "xl/sharedStrings.xml", """
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <si><r><t>Product </t></r><r><t>name</t></r></si><si><t>عطر</t></si>
                </sst>
                """);
            AddText(archive, "xl/worksheets/sheet1.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
                  <row r="1"><c r="A1" t="s"><v>0</v></c><c r="C1" t="inlineStr"><is><t>Price</t></is></c></row>
                  <row r="2"><c r="A2" t="s"><v>1</v></c><c r="C2"><f>10+5</f><v>999</v></c></row>
                </sheetData></worksheet>
                """);
        }
        using var catalog = new CatalogReader(example, "sample.xlsx", Limits);
        Assert.Equal("منتجات", Assert.Single(catalog.Sheets));
        var rows = catalog.Rows(0, token).ToArray();
        Assert.Equal(new[] { "Product name", "", "Price" }, rows[0].Cells);
        Assert.Equal(new[] { "عطر", "", "=10+5" }, rows[1].Cells);
        Assert.Equal(2, Assert.Single(rows[1].Formulas));
    }

    [Fact]
    public void Rejects_unsafe_zip_paths_and_limits_decoded_pixels()
    {
        using var file = new MemoryStream();
        using (var archive = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
            AddText(archive, "../outside.png", "untrusted");
        var error = Assert.Throws<IntakeException>(() => ImportFiles.OpenZip(file, Limits));
        Assert.Equal("Project.ArchivePath", error.Key);

        using var image = Picture();
        var small = new IntakeLimits(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["CatalogIntake:ImageSide"] = "2" }).Build());
        Assert.Equal("Project.ImageSize", Assert.Throws<IntakeException>(() => ImportFiles.ReadImage(image, small)).Key);
        image.Position = 0;
        Assert.Equal("image/png", ImportFiles.ReadImage(image, Limits).MediaType);
        Assert.True(image.CanRead);
    }

    [Fact]
    public void Thumbnail_is_a_bounded_webp_with_the_original_aspect_ratio()
    {
        using var image = Picture(640, 320);
        var (_, thumbnail) = ImportFiles.ReadImage(image, Limits);
        using var webp = new MemoryStream(thumbnail);
        using var codec = SKCodec.Create(webp);
        Assert.NotNull(codec);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal(192, codec.Info.Width);
        Assert.Equal(96, codec.Info.Height);
    }

    [Fact(Skip = "Dedicated isolated MySQL credentials are required.", SkipUnless = nameof(HasIsolatedConnections))]
    public async Task Imports_transactionally_and_enforces_roles_ownership_and_ambiguous_matching()
    {
        var token = TestContext.Current.CancellationToken;
        var ddl = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.MigrationVariable);
        var runtime = RegistrationDatabaseTests.ReadConnection(RegistrationDatabaseTests.RuntimeVariable);
        Assert.NotEqual(ddl.UserID, runtime.UserID);
        await using var admin = new RawnaqDbContext(TestDatabase.Options(ddl.ConnectionString));
        Assert.False(admin.Database.HasPendingModelChanges());
        await admin.Database.MigrateAsync(token);
        var first = new Account();
        first.Rename("Catalog test");
        var second = new Account();
        second.Rename("Other catalog workspace");
        admin.Accounts.AddRange(first, second);
        await admin.SaveChangesAsync(token);
        var now = DateTime.UtcNow;
        var store = new Store(first.Id, Guid.NewGuid(), "Perfume shop", now);
        store.SetProfile(new("#AABBCC", null, null, ContentLanguage.Both, WritingTone.Professional, null), null);
        var other = new Store(second.Id, Guid.NewGuid(), "Unrelated store", now);
        admin.Stores.AddRange(store, other);
        await admin.SaveChangesAsync(token);

        var services = new ServiceCollection();
        services.AddLogging().AddDataProtection();
        services.AddSingleton<IConfiguration>(TestDatabase.Configuration);
        var storage = new TestStorage();
        services.AddSingleton<IFileStorage>(storage);
        services.AddInfrastructure(runtime.ConnectionString);
        services.AddScoped<IAuthenticationService>(_ => new TestAuthentication());
        await using var provider = services.BuildServiceProvider();

        async Task<ClaimsPrincipal> AddActor(MerchantRole role, long workspace)
        {
            await using var scope = provider.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<RawnaqUser>>();
            var address = $"{Guid.NewGuid():N}@example.invalid";
            var user = new RawnaqUser { Kind = UserKind.Merchant, Email = address, UserName = address, EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            var secret = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            admin.MerchantMemberships.Add(new MerchantMembership { AccountId = workspace, UserId = user.Id, Role = role, JoinedAtUtc = now });
            admin.AccountSessions.Add(new AccountSession
            {
                Id = Guid.NewGuid(), UserId = user.Id, CreatedAtUtc = now, LastActiveAtUtc = now, ExpiresAtUtc = now.AddHours(1),
                Device = "Other", Browser = "Other",
                SecretHash = IdentitySessionEvents.SecretHash(new AuthenticationProperties(new Dictionary<string, string?>
                    { [IdentitySessionEvents.SecretKey] = secret }))!
            });
            await admin.SaveChangesAsync(token);
            return new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
                new Claim(IdentityAccess.MerchantClaim, "true"),
                new Claim(users.Options.ClaimsIdentity.SecurityStampClaimType, user.SecurityStamp!),
                new Claim("fixture-session", secret)
            ], "CatalogTest"));
        }

        async Task<T> As<T>(ClaimsPrincipal actor, Func<IProjects, Task<T>> action)
        {
            await using var scope = provider.CreateAsyncScope();
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            http.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = actor };
            try { return await action(scope.ServiceProvider.GetRequiredService<IProjects>()); }
            finally { http.HttpContext = null; }
        }

        var editor = await AddActor(MerchantRole.Editor, first.Id);
        var viewer = await AddActor(MerchantRole.Viewer, first.Id);
        var reviewer = await AddActor(MerchantRole.Reviewer, first.Id);
        var outsider = await AddActor(MerchantRole.Owner, second.Id);
        var creation = Guid.NewGuid();
        var input = new ProjectInput(store.Id, "April catalog", null);
        Assert.Equal("Project.StoreRequired", (await As(editor, x => x.SaveAsync(first.Id, null, creation, input with { StoreId = other.Id }, token))).Error);
        Assert.Equal("Project.Forbidden", (await As(reviewer, x => x.SaveAsync(first.Id, null, creation, input, token))).Error);
        var made = await As(editor, x => x.SaveAsync(first.Id, null, creation, input, token));
        Assert.Null(made.Error);
        var id = made.Id!.Value;
        Assert.Equal(id, (await As(editor, x => x.SaveAsync(first.Id, null, creation, input, token))).Id);
        Assert.Equal("Project.StoreRequired",
            (await As(editor, x => x.SaveAsync(first.Id, null, creation, input with { StoreId = other.Id }, token))).Error);
        Assert.Null(await As(outsider, x => x.ReadAsync(first.Id, id, token)));
        Assert.Null(await As(outsider, x => x.ReadAsync(second.Id, id, token)));
        var templateBytes = await As(viewer, x => Task.FromResult(x.ExampleTemplate()));
        using var template = new MemoryStream(templateBytes);
        using var templateReader = new CatalogReader(template, "rawnaq-example.xlsx", Limits);
        var templateRows = templateReader.Rows(0, token).ToArray();
        Assert.Equal(ProductField.Name, CatalogRules.Suggest(templateRows[0].Cells)[1]);
        Assert.Equal("منتج تجريبي", templateRows[1].Cells[1]);

        Task<ProjectView?> Read() => As(viewer, x => x.ReadAsync(first.Id, id, token));
        async Task<Guid> Version() => (await Read())!.Version;
        var version = await Version();
        var overrides = new StoreProfile(null, null, null, ContentLanguage.English, null, null);
        Assert.Equal(ProjectStep.Preferences, (await Read())!.Row.Step);
        Assert.Equal(ContentLanguage.Both, (await Read())!.Brand.Language);
        Assert.Null((await As(editor, x => x.PreferencesAsync(first.Id, id, version, Enhancement.RemoveBackground, overrides, token))).Error);
        Assert.Equal(ProjectStep.Upload, (await Read())!.Row.Step);
        Assert.Equal("Project.Stale", (await As(editor, x => x.ArchiveAsync(first.Id, id, version, true, token))).Error);

        const string csv = "SKU,اسم المنتج,السعر\r\nPERF-100,عطر أول,٢٥\r\nPERF-100,عطر ثان,invalid";
        var uploadKey = Guid.NewGuid();
        using var csvSource = Csv(csv);
        var upload = await As(editor, x => x.UploadAsync(first.Id, id, uploadKey, "products.csv", csvSource, null, token));
        Assert.Null(upload.Error);
        using var repeatedSource = Csv(csv);
        Assert.Equal(upload.Id, (await As(editor, x => x.UploadAsync(first.Id, id, uploadKey, "products.csv", repeatedSource, null, token))).Id);
        Assert.Equal(new ProjectImportProgress(1, 1, 0),
            ProjectImportProgress.From(await As(viewer, x => x.UploadsAsync(first.Id, id, token))));
        var sample = await As(viewer, x => x.PreviewAsync(first.Id, id, upload.Id!.Value, null, token));
        Assert.NotNull(sample);
        using var emptyReplacement = Csv("SKU,Name\n");
        Assert.Equal("Project.FileEmpty", (await As(editor, x => x.UploadAsync(first.Id, id, Guid.NewGuid(),
            "empty.csv", emptyReplacement, upload.Id, token))).Error);
        using var invalidReplacement = Csv("Name\n\"unfinished");
        var rejectedReplacement = await As(editor, x => x.UploadAsync(first.Id, id, Guid.NewGuid(), "replacement.csv",
            invalidReplacement, upload.Id, token));
        Assert.Equal("Project.CsvFormat", rejectedReplacement.Error);
        Assert.Equal(upload.Id, Assert.Single(await As(viewer, x => x.UploadsAsync(first.Id, id, token))).Id);
        version = await Version();
        var badMapping = new Dictionary<int, ProductField> { [0] = ProductField.Name, [1] = ProductField.Name };
        Assert.Equal("Project.MappingDuplicate", (await As(editor, x => x.MapAsync(first.Id, id, upload.Id!.Value, version, 0, badMapping, token))).Error);
        Assert.Null((await As(editor, x => x.MapAsync(first.Id, id, upload.Id!.Value, version, 0, sample.Mapping, token))).Error);
        Assert.Equal(ProjectStep.Review, (await Read())!.Row.Step);
        var invalid = await As(viewer, x => x.ReviewAsync(first.Id, id, null, CatalogFilter.Invalid, 1, token));
        Assert.NotNull(invalid);
        Assert.Equal(2, invalid.Summary.InvalidProducts);
        Assert.Equal(2, invalid.Items.Count);
        Assert.All(invalid.Items, item => Assert.Contains("Project.DuplicateSku", item.Issues));
        var invalidId = Assert.Single(invalid.Items, item => item.SourceRow == 3).Id;
        version = await Version();
        Assert.Equal("Project.ConfirmInvalid", (await As(editor, x => x.ConfirmAsync(first.Id, id, version, token))).Error);
        var edited = new Dictionary<ProductField, string?>
        {
            [ProductField.Name] = "عطر ثان بعد التصحيح", [ProductField.Sku] = "PERF-100", [ProductField.Price] = "35"
        };
        Assert.Equal("Project.Forbidden", (await As(viewer, x => x.SaveProductAsync(first.Id, id, invalidId, version, edited, token))).Error);
        var duplicate = await As(editor, x => x.SaveProductAsync(first.Id, id, invalidId, version, edited, token));
        Assert.Equal("Project.DuplicateSku", duplicate.Error);
        Assert.Equal("values[Sku]", duplicate.Field);
        edited[ProductField.Sku] = "PERF-200";
        edited[ProductField.Identifier] = "PERF-100";
        Assert.Null((await As(editor, x => x.SaveProductAsync(first.Id, id, invalidId, version, edited, token))).Error);
        var product = await As(reviewer, x => x.ProductAsync(first.Id, id, invalidId, token));
        Assert.Equal("invalid", product!.Original![2]);
        Assert.Equal("35", product.Values[ProductField.Price]);
        var emptyProductImages = await As(reviewer, x => x.ImagesAsync(first.Id, id, null, invalidId, 1, token));
        Assert.NotNull(emptyProductImages);
        Assert.Empty(emptyProductImages.Items);
        Assert.Equal(product.Values[ProductField.Name], emptyProductImages.ProductName);

        using var image = Picture();
        Assert.Null((await As(editor, x => x.UploadAsync(first.Id, id, Guid.NewGuid(), "PERF-100-1.png", image, null, token))).Error);
        Assert.Equal(new ProjectImportProgress(2, 1, 1),
            ProjectImportProgress.From(await As(viewer, x => x.UploadsAsync(first.Id, id, token))));
        Assert.Equal(ProjectStep.Mapping, (await Read())!.Row.Step);
        Assert.Single((await As(viewer, x => x.ImagesAsync(first.Id, id, MatchState.Conflict, null, 1, token)))!.Items);
        version = await Version();
        Assert.Null((await As(editor, x => x.MatchAsync(first.Id, id, version, token))).Error);
        var images = await As(viewer, x => x.ImagesAsync(first.Id, id, MatchState.Conflict, null, 1, token));
        var conflict = Assert.Single(images!.Items);
        Assert.Null(conflict.ProductId);
        version = await Version();
        Assert.Equal("Project.ConfirmConflicts", (await As(editor, x => x.ConfirmAsync(first.Id, id, version, token))).Error);
        Assert.Null(await As(outsider, x => x.OpenImageAsync(first.Id, id, conflict.Id, token)));
        Assert.Null(await As(outsider, x => x.OpenThumbnailAsync(first.Id, id, conflict.Id, token)));
        var opensBeforeThumbnail = storage.OpenCount;
        var thumbnail = await As(viewer, x => x.OpenThumbnailAsync(first.Id, id, conflict.Id, token));
        Assert.NotNull(thumbnail);
        Assert.Equal("image/webp", thumbnail.MediaType);
        Assert.Equal(opensBeforeThumbnail + 1, storage.OpenCount);
        using var thumbnailCopy = new MemoryStream();
        await using (var stream = thumbnail.Stream) await stream.CopyToAsync(thumbnailCopy, token);

        var key = await admin.Set<CatalogImage>().Where(row => row.AccountId == first.Id && row.ProjectId == id && row.Id == conflict.Id)
            .Select(row => row.StorageKey).SingleAsync(token);
        await storage.DeleteAsync(ImportFiles.ThumbnailKey(key), token);
        var legacyThumbnail = await As(viewer, x => x.OpenThumbnailAsync(first.Id, id, conflict.Id, token));
        Assert.NotNull(legacyThumbnail);
        using var legacyCopy = new MemoryStream();
        await using (var stream = legacyThumbnail.Stream) await stream.CopyToAsync(legacyCopy, token);
        Assert.Equal(thumbnailCopy.ToArray(), legacyCopy.ToArray());

        var original = await As(viewer, x => x.OpenImageAsync(first.Id, id, conflict.Id, token));
        Assert.NotNull(original);
        await using (var stream = original.Stream)
        {
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy, token);
            Assert.Equal(image.ToArray(), copy.ToArray());
        }
        Assert.Null((await As(editor, x => x.ChangeImageAsync(first.Id, id, conflict.Id, version, invalidId, false, true, 0, token))).Error);
        version = await Version();
        var confirmations = await Task.WhenAll(As(editor, x => x.ConfirmAsync(first.Id, id, version, token)),
            As(editor, x => x.ConfirmAsync(first.Id, id, version, token)));
        Assert.All(confirmations, result => Assert.Null(result.Error));
        var confirmed = (await Read())!;
        Assert.Equal(2, confirmed.Row.Products);
        Assert.Equal(1, confirmed.Row.Images);
        Assert.Equal(ProjectStatus.ReadyForProcessing, confirmed.Row.Status);
        Assert.Null((await As(editor, x => x.ArchiveAsync(first.Id, id, confirmed.Version, true, token))).Error);
        version = await Version();
        Assert.Null((await As(editor, x => x.ArchiveAsync(first.Id, id, version, false, token))).Error);
        Assert.Equal(ProjectStatus.ReadyForProcessing, (await Read())!.Row.Status);
        Assert.Equal(1, await admin.AuditLog.CountAsync(row => row.EntityType == "Project" && row.TargetId == id &&
            row.Action == "ProjectImportConfirmed", token));

        using var replacement = Csv("SKU,Name\nNEW-1,New item");
        var replacementOperation = Guid.NewGuid();
        var replaced = await As(editor, x => x.UploadAsync(first.Id, id, replacementOperation, "replacement.csv", replacement, upload.Id, token));
        Assert.Null(replaced.Error);
        using var sameReplacement = Csv("SKU,Name\nNEW-1,New item");
        Assert.Equal(replaced.Id, (await As(editor, x => x.UploadAsync(first.Id, id, replacementOperation,
            "replacement.csv", sameReplacement, upload.Id, token))).Id);
        var current = (await Read())!;
        Assert.Equal(ProjectStatus.MappingRequired, current.Row.Status);
        Assert.Equal(0, current.Row.Products);
        Assert.Equal(1, current.Row.Images);

        admin.MerchantMemberships.Add(new MerchantMembership
        {
            AccountId = second.Id, Role = MerchantRole.Editor, JoinedAtUtc = now,
            UserId = long.Parse(editor.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture)
        });
        await admin.SaveChangesAsync(token);

        var otherCreated = await As(editor, x => x.SaveAsync(second.Id, null, creation, new(other.Id, "Second workspace catalog", null), token));
        Assert.Null(otherCreated.Error);
        var otherProject = otherCreated.Id!.Value;
        Assert.NotEqual(id, otherProject);
        Task<ProjectView?> ReadOther() => As(editor, x => x.ReadAsync(second.Id, otherProject, token));
        var otherVersion = (await ReadOther())!.Version;
        Assert.Null((await As(editor, x => x.PreferencesAsync(second.Id, otherProject, otherVersion,
            Enhancement.RemoveBackground, overrides, token))).Error);
        using var otherSource = Csv("SKU,Name\nOTHER-1,Other workspace item");
        var otherUpload = await As(editor, x => x.UploadAsync(second.Id, otherProject, Guid.NewGuid(), "other.csv", otherSource, null, token));
        Assert.Null(otherUpload.Error);
        var otherUploadId = otherUpload.Id!.Value;
        otherVersion = (await ReadOther())!.Version;
        var otherProduct = await As(editor, x => x.SaveProductAsync(second.Id, otherProject, null, otherVersion, edited, token));
        Assert.Null(otherProduct.Error);
        var otherProductId = otherProduct.Id!.Value;
        var localProduct = await As(editor, x => x.SaveProductAsync(first.Id, id, null, current.Version, edited, token));
        Assert.Null(localProduct.Error);
        var localProductId = localProduct.Id!.Value;
        version = await Version();
        otherVersion = (await ReadOther())!.Version;

        Assert.Null(await As(editor, x => x.ReadAsync(first.Id, otherProject, token)));
        Assert.Null(await As(editor, x => x.ReadAsync(second.Id, id, token)));
        Assert.Equal("Project.Missing", (await As(editor, x => x.ArchiveAsync(first.Id, otherProject, otherVersion, true, token))).Error);
        Assert.Empty((await As(editor, x => x.ListAsync(first.Id, new(null, null, other.Id, ProjectSort.Name, 1), token)))!.Items);
        Assert.DoesNotContain(await As(editor, x => x.StoresAsync(first.Id, null, other.Id, token)), option => option.Id == other.Id);

        var opensBefore = storage.OpenCount;
        Assert.Null(await As(editor, x => x.PreviewAsync(first.Id, id, otherUploadId, null, token)));
        Assert.Equal("Project.Missing", (await As(editor, x => x.MapAsync(first.Id, id, otherUploadId, version, 0, sample.Mapping, token))).Error);
        Assert.Equal("Project.Missing", (await As(editor, x => x.RemoveUploadAsync(first.Id, id, otherUploadId, version, token))).Error);
        using var forgedReplacement = Csv("SKU,Name\nNEW-1,New item");
        Assert.Equal("Project.ReplaceKind", (await As(editor, x => x.UploadAsync(first.Id, id, replacementOperation,
            "replacement.csv", forgedReplacement, otherUploadId, token))).Error);
        Assert.Equal(0L, forgedReplacement.Position);
        Assert.Null(await As(editor, x => x.ProductAsync(first.Id, id, otherProductId, token)));
        Assert.Null(await As(editor, x => x.ImagesAsync(first.Id, id, null, otherProductId, 1, token)));
        Assert.Equal("Project.Missing", (await As(editor, x => x.SaveProductAsync(first.Id, id, otherProductId, version, edited, token))).Error);
        Assert.Equal("Project.Missing", (await As(editor, x => x.RemoveProductsAsync(first.Id, id, version, [localProductId, otherProductId], token))).Error);
        Assert.Equal("Project.ImageProduct",
            (await As(editor, x => x.ChangeImageAsync(first.Id, id, conflict.Id, version, otherProductId, false, true, 0, token))).Error);
        Assert.Null(await As(editor, x => x.OpenImageAsync(second.Id, otherProject, conflict.Id, token)));
        Assert.Null(await As(editor, x => x.OpenThumbnailAsync(second.Id, otherProject, conflict.Id, token)));
        Assert.Null(await As(editor, x => x.OpenThumbnailAsync(second.Id, id, conflict.Id, token)));
        Assert.Equal("Project.Missing",
            (await As(editor, x => x.ChangeImageAsync(second.Id, otherProject, conflict.Id, otherVersion, otherProductId, true, false, 0, token))).Error);
        Assert.Equal(opensBefore, storage.OpenCount);

        await TestDatabase.AssertServerErrorAsync(() => admin.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE Projects SET StoreId = {other.Id} WHERE Id = {id} AND AccountId = {first.Id}", token), 1452);
        await TestDatabase.AssertServerErrorAsync(() => admin.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ProjectProducts SET UploadId = {otherUploadId} WHERE Id = {localProductId} AND AccountId = {first.Id} AND ProjectId = {id}", token), 1452);
        await TestDatabase.AssertServerErrorAsync(() => admin.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ProjectImages SET ProductId = {otherProductId} WHERE Id = {conflict.Id} AND AccountId = {first.Id} AND ProjectId = {id}", token), 1452);
        Assert.Equal(version, await Version());
        Assert.Equal(otherVersion, (await ReadOther())!.Version);
        Assert.NotNull(await As(editor, x => x.ProductAsync(first.Id, id, localProductId, token)));
        Assert.NotNull(await As(editor, x => x.PreviewAsync(second.Id, otherProject, otherUploadId, null, token)));
        Assert.NotNull(await As(editor, x => x.ProductAsync(second.Id, otherProject, otherProductId, token)));

        using var nextSource = Csv("SKU,Name\nOTHER-2,Second import");
        var nextUpload = await As(editor, x => x.UploadAsync(second.Id, otherProject, Guid.NewGuid(), "next.csv", nextSource, null, token));
        Assert.Null(nextUpload.Error);
        var fields = new Dictionary<int, ProductField> { [0] = ProductField.Sku, [1] = ProductField.Name };
        otherVersion = (await ReadOther())!.Version;
        Assert.Null((await As(editor, x => x.MapAsync(second.Id, otherProject, otherUploadId, otherVersion, 0, fields, token))).Error);
        var awaitingNext = (await ReadOther())!;
        Assert.Equal(ProjectStep.Mapping, awaitingNext.Row.Step);
        Assert.Equal(ProjectStatus.MappingRequired, awaitingNext.Row.Status);
        Assert.Equal(new ProjectImportProgress(2, 2, 1),
            ProjectImportProgress.From(await As(editor, x => x.UploadsAsync(second.Id, otherProject, token))));
        Assert.Null((await As(editor, x => x.MapAsync(second.Id, otherProject, nextUpload.Id!.Value, awaitingNext.Version, 0, fields, token))).Error);
        Assert.Equal(ProjectStep.Review, (await ReadOther())!.Row.Step);
        Assert.Equal(new ProjectImportProgress(2, 2, 2),
            ProjectImportProgress.From(await As(editor, x => x.UploadsAsync(second.Id, otherProject, token))));

        using var archive = new MemoryStream();
        using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in new[] { "OTHER-1/side.png", "OTHER-1-2.png", "unassigned.png" })
            {
                using var picture = Picture();
                using var entry = zip.CreateEntry(name).Open();
                await picture.CopyToAsync(entry, token);
            }
        }
        archive.Position = 0;
        var zipUpload = await As(editor, x => x.UploadAsync(second.Id, otherProject, Guid.NewGuid(), "photos.zip", archive, null, token));
        Assert.Null(zipUpload.Error);
        var matched = await As(editor, x => x.ReviewAsync(second.Id, otherProject, "OTHER-1", CatalogFilter.All, 1, token));
        var matchedProduct = Assert.Single(matched!.Items);
        Assert.Equal(2, matchedProduct.Images);
        Assert.Equal(1, matched.Summary.UnmatchedImages);
        Assert.Equal(2, matched.Summary.AutomaticImages);
        otherVersion = (await ReadOther())!.Version;
        Assert.Null((await As(editor, x => x.RemoveUploadAsync(second.Id, otherProject, zipUpload.Id!.Value, otherVersion, token))).Error);
        Assert.Equal(0, (await ReadOther())!.Row.Images);
        Assert.Null(await As(editor, x => x.OpenImageAsync(second.Id, otherProject, matchedProduct.Primary!.Value, token)));
    }

    private static MemoryStream Csv(string text) => new(Encoding.UTF8.GetBytes(text));

    private static MemoryStream Picture(int width = 4, int height = 4)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Blue);
        using var bytes = bitmap.Encode(SKEncodedImageFormat.Png, 90);
        return new MemoryStream(bytes.ToArray());
    }

    private static void AddText(ZipArchive archive, string path, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private sealed class TestStorage : IFileStorage
    {
        private readonly Dictionary<string, byte[]> objects = [];
        public int OpenCount { get; private set; }
        public async Task PutAsync(string key, Stream source, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await source.CopyToAsync(buffer, cancellationToken);
            objects.Add(key, buffer.ToArray());
        }

        public Task<Stream?> OpenAsync(string key, CancellationToken cancellationToken)
        {
            OpenCount++;
            return Task.FromResult<Stream?>(objects.TryGetValue(key, out var value) ? new MemoryStream(value) : null);
        }

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            objects.Remove(key);
            return Task.CompletedTask;
        }
    }

    private sealed class TestAuthentication : IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(context.User,
                new AuthenticationProperties(new Dictionary<string, string?>
                    { [IdentitySessionEvents.SecretKey] = context.User.FindFirstValue("fixture-session") }), scheme!)));
        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => throw new NotSupportedException();
    }
}
