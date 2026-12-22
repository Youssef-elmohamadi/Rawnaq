using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Rawnaq.Application.Accounts;
using Rawnaq.Application.Projects;
using Rawnaq.Application.Stores;
using Rawnaq.Domain.Projects;
using Rawnaq.Domain.Stores;
using static RawnaqQA.Launcher;

namespace RawnaqQA;

internal sealed partial class Scenario
{
    private sealed record Sample(long Workspace, long Project, long[] Products);
    private Sample original = null!, comparison = null!, trial = null!, excess = null!, other = null!;
    private static readonly StoreProfile Profile = new(null, null, null, ContentLanguage.Both, WritingTone.Friendly, null);

    private async Task PreparePaidAsync(IServiceProvider provider, long workspace)
    {
        var projects = provider.GetRequiredService<IProjects>();
        original = await SampleAsync(projects, workspace, "R11 · Original", 2);
        comparison = await SampleAsync(projects, workspace, "R12 · Comparison", 2);
    }

    private async Task PrepareTrialAsync(IServiceProvider provider, long workspace)
    {
        Stage = "R13 second owner workspace";
        var annex = (await provider.GetRequiredService<IAccountSettings>()
            .CreateWorkspaceAsync("Lotus Annex", Guid.NewGuid(), default))!.Value;
        Require((await provider.GetRequiredService<IStores>().SaveAsync(annex, null, Guid.NewGuid(),
            new("Annex Shop", null, StorePlatform.Salla, null, null, Profile), null, false, default)).Outcome == StoreOutcome.Saved);
        var projects = provider.GetRequiredService<IProjects>();
        trial = await SampleAsync(projects, workspace, "R13 · Trial 3x3", 3, 3);
        excess = await SampleAsync(projects, workspace, "R13 · Limits 4x4", 4, 4);
        other = await SampleAsync(projects, annex, "R13 · Same owner", 3, 3);
    }

    private static async Task<long> NewProjectAsync(IProjects projects, long workspace, string name, bool images)
    {
        Stage = name + " project";
        var store = (await projects.StoresAsync(workspace, null, null, default)).Single();
        var created = await projects.SaveAsync(workspace, null, Guid.NewGuid(), new(store.Id, name, null), default);
        Require(created.Error == null);
        var id = created.Id!.Value;
        var row = await projects.ReadAsync(workspace, id, default);
        Require((await projects.PreferencesAsync(workspace, id, row!.Version,
            images ? Enhancement.RemoveBackground : Enhancement.ImproveTitle, Profile, default)).Error == null);
        return id;
    }

    private static async Task UploadAsync(IProjects projects, long workspace, long id, string name, byte[] bytes, int? sheet)
    {
        Stage = "upload " + name;
        using var stream = new MemoryStream(bytes);
        var result = await projects.UploadAsync(workspace, id, Guid.NewGuid(), name, stream, null, default);
        Require(result.Error == null);
        if (sheet == null) return;
        Stage = "mapping " + name;
        var upload = result.Id!.Value;
        var preview = await projects.PreviewAsync(workspace, id, upload, sheet, default);
        Require(preview != null && preview.Sheet == sheet && preview.Mapping[0] == ProductField.Sku &&
            preview.Mapping[1] == ProductField.Name && preview.Mapping[2] == ProductField.Price);
        if (sheet == 1) Require(preview!.Sheets.SequenceEqual(["Ignore", "Products"]));
        var version = (await projects.ReadAsync(workspace, id, default))!.Version;
        Require((await projects.MapAsync(workspace, id, upload, version, sheet.Value, preview!.Mapping, default)).Error == null);
    }

    private static async Task<Sample> SampleAsync(IProjects projects, long workspace, string name, int count, int images = 0)
    {
        var id = await NewProjectAsync(projects, workspace, name, images > 0);
        var rows = Enumerable.Range(1, count).Select(i => $"ITEM{i},Sample {i},{i * 10}");
        await UploadAsync(projects, workspace, id, "items.csv", Encoding.UTF8.GetBytes("SKU,Name,Price\r\n" +
            string.Join("\r\n", rows)), 0);
        if (images > 0)
        {
            using var data = new MemoryStream();
            using (var zip = new ZipArchive(data, ZipArchiveMode.Create, leaveOpen: true))
                for (var i = 1; i <= count; i++)
                    for (var j = 1; j <= images; j++)
                    {
                        using var output = zip.CreateEntry($"ITEM{i}-{j}.png").Open();
                        output.Write(Pass5Files.Picture(i * 5 + j));
                    }
            await UploadAsync(projects, workspace, id, "originals.zip", data.ToArray(), null);
        }
        Stage = name + " confirmed selection";
        var version = (await projects.ReadAsync(workspace, id, default))!.Version;
        Require((await projects.ConfirmAsync(workspace, id, version, default)).Error == null);
        var review = (await projects.ReviewAsync(workspace, id, null, CatalogFilter.All, 1, default))!;
        Require(review.Total == count && review.Items.All(p => p.Images == images && p.Issues == null));
        return new(workspace, id, review.Items.Select(p => p.Id).Order().ToArray());
    }

    private async Task CheckImportsAsync(IServiceProvider provider, long workspace)
    {
        var projects = provider.GetRequiredService<IProjects>();
        foreach (var name in new[] { "clean.xlsx", "corrections.csv", "conflict.csv" })
        {
            var clean = name == "clean.xlsx";
            var id = await NewProjectAsync(projects, workspace, "QA " + name, false);
            async Task<Guid> Version() => (await projects.ReadAsync(workspace, id, default))!.Version;
            async Task<ReviewPage> Read() => (await projects.ReviewAsync(workspace, id, null, CatalogFilter.All, 1, default))!;
            Task Upload(string file, int? sheet) => UploadAsync(projects, workspace, id, file,
                File.ReadAllBytes(Path.Combine(fixtures!, file)), sheet);
            await Upload(name, clean ? 1 : 0);
            Stage = "R06 " + name;
            var review = await Read();
            if (name == "corrections.csv")
            {
                Require(review.Total == 3 && review.Summary.InvalidProducts == 3 &&
                    review.Items.Any(p => p.Name == "عطر، ورد, أصلي"));
                Require((await projects.ConfirmAsync(workspace, id, await Version(), default)).Error == "Project.ConfirmInvalid");
                foreach (var n in new[] { 3, 4 })
                {
                    var item = review.Items.Single(p => p.SourceRow == n);
                    var values = new Dictionary<ProductField, string?> { [ProductField.Name] = item.Name,
                        [ProductField.Sku] = n == 3 ? "FIXED" : "BAD", [ProductField.Price] = n == 3 ? "30" : "35" };
                    Require((await projects.SaveProductAsync(workspace, id, item.Id, await Version(), values, default)).Error == null);
                    var saved = (await projects.ProductAsync(workspace, id, item.Id, default))!;
                    Require(saved.Original![n == 3 ? 0 : 2] == (n == 3 ? "DUP" : "invalid"));
                }
            }
            else
            {
                if (clean) Require(review.Items.Select(p => p.Sku).Order().SequenceEqual(["QA01","QA02","QA03","QA04"]));
                await Upload(clean ? "clean.zip" : "conflict.zip", null);
                Stage = "R07 " + name;
                var summary = (await Read()).Summary;
                if (clean) Require(summary is { AutomaticImages: 4, MatchedProducts: 4, Conflicts: 0 });
                else
                {
                    Require(summary is { AutomaticImages: 1, Conflicts: 1, UnmatchedImages: 2 });
                    Require((await projects.ConfirmAsync(workspace, id, await Version(), default)).Error == "Project.ConfirmConflicts");
                    var images = (await projects.ImagesAsync(workspace, id, null, null, 1, default))!.Items;
                    foreach (var image in images.Where(i => i.ProductId == null))
                    {
                        var sku = image.Match == MatchState.Conflict ? "SHARED" : "ONE";
                        var target = review.Items.Single(p => p.Sku == sku).Id;
                        Require((await projects.ChangeImageAsync(workspace, id, image.Id, await Version(), target,
                            false, true, 0, default)).Error == null);
                        Require((await Read()).Items.Single(p => p.Id == target).Primary == image.Id);
                    }
                }
            }
            Stage = "R08 " + name;
            var before = (await Read()).Summary;
            var version = await Version();
            Require(before.InvalidProducts == 0 && before.Conflicts == 0);
            Require((await projects.ConfirmAsync(workspace, id, version, default)).Error == null);
            Require((await projects.ConfirmAsync(workspace, id, version, default)).Error == null);
            Require((await Read()).Summary == before);
        }
        Console.WriteLine("R06-R08 editor imports, original values, matches, cover and confirmation replay passed.");
    }
}
