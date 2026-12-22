using Rawnaq.Application.Projects;

namespace Rawnaq.Web.Presentation;

public sealed record ProjectImportProgress(int Files, int Catalogs, int MappedCatalogs)
{
    public static ProjectImportProgress From(IReadOnlyList<IntakeUpload> files) => new(
        files.Count,
        files.Count(file => file.Kind == UploadKind.Catalog),
        files.Count(file => file.Kind == UploadKind.Catalog && file.Mapped));
}
