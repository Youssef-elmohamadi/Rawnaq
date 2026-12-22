using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;

namespace Rawnaq.Infrastructure.Projects;

internal sealed partial class ProjectService
{
    public async Task<SheetPreview?> PreviewAsync(long workspace, long project, long upload, int? sheet, CancellationToken token)
    {
        if (!await CanReadAsync(workspace, project, token)) return null;
        var file = await CatalogAsync(workspace, project, upload, token);
        if (file is null) return null;
        try
        {
            await using var spool = await CatalogSpoolAsync(file, token);
            using var reader = new CatalogReader(spool, file.Name, limits);
            var selected = Math.Clamp(sheet ?? file.Sheet ?? 0, 0, reader.Sheets.Count - 1);
            var preview = reader.Rows(selected, token).Take(7).ToList();
            var headers = preview.FirstOrDefault()?.Cells ?? [];
            var saved = selected == file.Sheet && file.MappingJson is not null
                ? JsonSerializer.Deserialize<Dictionary<int, ProductField>>(file.MappingJson)
                : null;
            return new(reader.Sheets, selected, headers,
                preview.Skip(1).Select(row => row.Cells.Select(value => value.Length > 240 ? value[..240] + "…" : value).ToArray()).ToArray(),
                saved ?? CatalogRules.Suggest(headers.Select(value => value.Length > 240 ? value[..240] : value).ToArray()));
        }
        catch (Exception error) when (error is IntakeException or IOException or UnauthorizedAccessException || InvalidFile(error))
        {
            logger.LogWarning("A catalog could not be opened for preview.");
            return null;
        }
    }

    public async Task<ProjectResult> MapAsync(long workspace, long project, long upload, Guid version, int sheet,
        IReadOnlyDictionary<int, ProductField> mapping, CancellationToken token)
    {
        if (await AccessAsync(workspace, token) is not { Edit: true }) return new("Project.Forbidden");
        var file = await CatalogAsync(workspace, project, upload, token);
        if (file is null) return new("Project.Missing");
        if (mapping.Count is < 1 or > 128 || mapping.Values.Any(field => !Enum.IsDefined(field) || field == ProductField.Ignore))
            return new("Project.MappingInvalid", Field: "Mapping");
        if (mapping.Values.Distinct().Count() != mapping.Count) return new("Project.MappingDuplicate", Field: "Mapping");
        if (!mapping.Values.Contains(ProductField.Name)) return new("Project.MappingName", Field: "Mapping");

        try
        {
            await using var spool = await CatalogSpoolAsync(file, token);
            using var reader = new CatalogReader(spool, file.Name, limits);
            using var rows = reader.Rows(sheet, token).GetEnumerator();
            if (!rows.MoveNext()) return new("Project.FileEmpty", Field: "Mapping");
            var header = rows.Current;
            if (mapping.Keys.Any(index => index < 0 || index >= header.Cells.Length || header.Formulas.Contains(index)))
                return new("Project.MappingInvalid", Field: "Mapping");
            return await ChangeAsync(workspace, project, version, "ProjectMappingSaved", async (row, cancellation) =>
            {
                if (!CanChangeIntake(row)) return new("Project.ReadOnly");
                var current = await AvailableUploads(workspace, project).SingleOrDefaultAsync(value =>
                    value.Id == upload && value.Kind == UploadKind.Catalog, cancellation);
                if (current is null) return new("Project.Missing");

                var previous = Products(workspace, project).Where(product => product.UploadId == upload);
                var remaining = await Products(workspace, project).CountAsync(product => product.UploadId != upload, cancellation);
                var startingCount = remaining;
                await ApplyProductRemovalAsync(workspace, project, previous, cancellation);
                var revision = Guid.NewGuid();
                var batch = new List<CatalogProduct>(64);
                var batchCharacters = 0;
                while (rows.MoveNext())
                {
                    if (++remaining > limits.Products) return new("Project.RowLimit", Field: "Mapping");
                    var value = rows.Current;
                    var raw = mapping.Where(pair => pair.Key < value.Cells.Length && !value.Formulas.Contains(pair.Key))
                        .ToDictionary(pair => pair.Value, pair => value.Cells[pair.Key]);
                    var original = JsonSerializer.Serialize(value.Cells);
                    var product = new CatalogProduct
                    {
                        AccountId = workspace, ProjectId = project, UploadId = upload, MappingVersion = revision,
                        SourceRow = value.Number, OriginalJson = original
                    };
                    var mappedFormula = mapping.Keys.Any(value.Formulas.Contains);
                    SetProduct(product, raw, mappedFormula ? "Project.ProductFormula" : null);
                    batch.Add(product);
                    batchCharacters += original.Length + product.ValuesJson.Length;
                    if (batch.Count >= 64 || batchCharacters >= 512_000)
                    {
                        await SaveBatchAsync(batch, cancellation);
                        batchCharacters = 0;
                    }
                }
                if (remaining == startingCount) return new("Project.FileEmpty", Field: "Mapping");
                await SaveBatchAsync(batch, cancellation);
                var pending = await PendingMappingAsync(workspace, project, cancellation, upload);
                current.Sheet = sheet;
                current.MappingJson = JsonSerializer.Serialize(mapping);
                current.MappingVersion = revision;
                await ResetAutomaticAsync(workspace, project, cancellation);
                if (!pending) await MatchImagesAsync(workspace, project, cancellation);
                row.UpdateIntake(pending ? ProjectStep.Mapping : ProjectStep.Review, pending);
                return new();
            }, token);
        }
        catch (IntakeException error) { return new(error.Key, Field: "Mapping"); }
        catch (Exception error) when (InvalidFile(error)) { return new("Project.FileInvalid", Field: "Mapping"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("A catalog could not be read for mapping.");
            return new("Project.StorageUnavailable", Field: "Mapping");
        }
    }

    private async Task SaveBatchAsync(List<CatalogProduct> products, CancellationToken token)
    {
        if (products.Count == 0) return;
        database.AddRange(products);
        await database.SaveChangesAsync(token);
        var keys = products.SelectMany(product => MatchKeys(product, ProductValues(product))).ToArray();
        database.AddRange(keys);
        await database.SaveChangesAsync(token);
        foreach (var entity in keys) database.Entry(entity).State = EntityState.Detached;
        foreach (var product in products) database.Entry(product).State = EntityState.Detached;
        products.Clear();
    }

    private Task<CatalogUpload?> CatalogAsync(long workspace, long project, long upload, CancellationToken token) =>
        AvailableUploads(workspace, project).AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == upload && row.Kind == UploadKind.Catalog, token);

    private async Task<FileStream> CatalogSpoolAsync(CatalogUpload file, CancellationToken token)
    {
        await using var input = await storage.OpenAsync(file.StorageKey, token) ?? throw new IOException("Catalog file is unavailable.");
        var spool = ImportFiles.Temporary();
        try
        {
            var (_, digest) = await ImportFiles.CopyAsync(input, spool, limits.CatalogBytes, token);
            if (digest != file.Digest) throw new InvalidDataException();
            return spool;
        }
        catch
        {
            await spool.DisposeAsync();
            throw;
        }
    }

    public byte[] ExampleTemplate()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Entry("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Entry("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Entry("xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets><sheet name="Products" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);
            Entry("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                </Relationships>
                """);
            Entry("xl/worksheets/sheet1.xml", """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1">
                      <c r="A1" t="inlineStr"><is><t>SKU</t></is></c><c r="B1" t="inlineStr"><is><t>Product name</t></is></c>
                      <c r="C1" t="inlineStr"><is><t>Category</t></is></c><c r="D1" t="inlineStr"><is><t>Price</t></is></c>
                      <c r="E1" t="inlineStr"><is><t>Images</t></is></c>
                    </row>
                    <row r="2">
                      <c r="A2" t="inlineStr"><is><t>EXAMPLE-001</t></is></c><c r="B2" t="inlineStr"><is><t>منتج تجريبي</t></is></c>
                      <c r="C2" t="inlineStr"><is><t>Example</t></is></c><c r="D2"><v>25</v></c>
                      <c r="E2" t="inlineStr"><is><t>EXAMPLE-001.jpg</t></is></c>
                    </row>
                  </sheetData>
                </worksheet>
                """);
            void Entry(string path, string xml)
            {
                using var writer = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
                writer.Write(xml);
            }
        }
        return buffer.ToArray();
    }
}
