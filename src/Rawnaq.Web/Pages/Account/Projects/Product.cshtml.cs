using Microsoft.AspNetCore.Mvc;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;
using Rawnaq.Web.Localization;
using Rawnaq.Web.Presentation;

namespace Rawnaq.Web.Pages.Account.Projects;

public sealed record ProductEditorFields(ProductModel Page, IReadOnlyList<ProductField> Fields);

public sealed class ProductModel(IProjects projects, UiText text) : ProjectPageModel(projects, text)
{
    public ProductView? Product { get; private set; }
    public IReadOnlyDictionary<ProductField, string?> Values { get; private set; } = new Dictionary<ProductField, string?>();

    protected override IReadOnlyList<BreadcrumbSpec> BreadcrumbTail =>
        [ReviewBreadcrumb, new(Product is null ? Labels["Project.AddProduct"] : Product.Values.GetValueOrDefault(ProductField.Name) ?? Labels["Project.UnnamedProduct"])];

    public async Task<IActionResult> OnGetAsync([FromRoute] long tenantId, [FromRoute] long projectId,
        [FromRoute] long? productId, CancellationToken token) =>
        await PrepareAsync(tenantId, projectId, productId, token) ?? Page();

    public async Task<IActionResult> OnPostAsync([FromRoute] long tenantId, [FromRoute] long projectId, [FromRoute] long? productId,
        Guid version, Dictionary<ProductField, string?> values, CancellationToken token)
    {
        if (await PrepareAsync(tenantId, projectId, productId, token) is { } failure) return failure;
        Values = values;
        if (!ModelState.IsValid) return Page();
        if (Error(await Projects.SaveProductAsync(tenantId, projectId, productId, version, values, token)) is { } error) return error;
        Notice("Project.ProductSaved");
        return To("./Review");
    }

    private async Task<IActionResult?> PrepareAsync(long workspace, long project, long? product, CancellationToken token)
    {
        if (await LoadAsync(workspace, project, token) is { } error) return error;
        if (product is not { } id)
            return CanEdit && View.Row.Step >= ProjectStep.Upload ? null : Forbid();
        Product = await Projects.ProductAsync(workspace, project, id, token);
        if (Product is null) return NotFound();
        Values = Product.Values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value);
        return null;
    }
}
