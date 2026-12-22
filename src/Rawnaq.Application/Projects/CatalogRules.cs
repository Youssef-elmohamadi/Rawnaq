using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Rawnaq.Application.Projects;

public static class CatalogRules
{
    private static readonly IReadOnlyDictionary<string, ProductField> Aliases = new Dictionary<ProductField, string[]>
    {
        [ProductField.Sku] = ["SKU", "Variant SKU", "Product SKU", "Item code", "رمز المنتج", "رمز التخزين", "رمز المخزون"],
        [ProductField.Name] = ["Name", "Title", "Product name", "Product title", "اسم المنتج", "اسم", "العنوان"],
        [ProductField.Identifier] = ["ID", "Product ID", "Item ID", "Handle", "Barcode", "معرف المنتج", "الباركود"],
        [ProductField.Description] = ["Description", "Body HTML", "Product description", "الوصف", "وصف المنتج"],
        [ProductField.Category] = ["Category", "Product category", "Type", "الفئة", "التصنيف", "القسم"],
        [ProductField.Brand] = ["Brand", "Vendor", "Manufacturer", "العلامة التجارية", "الماركة"],
        [ProductField.Price] = ["Price", "Regular price", "Variant price", "السعر", "السعر الأصلي"],
        [ProductField.DiscountedPrice] = ["Sale price", "Discounted price", "Special price", "سعر التخفيض", "السعر المخفض", "سعر الخصم"],
        [ProductField.Stock] = ["Stock", "Quantity", "Inventory", "Stock quantity", "Variant Inventory Qty", "المخزون", "الكمية", "كمية المخزون"],
        [ProductField.Weight] = ["Weight", "Variant Grams", "الوزن"],
        [ProductField.Dimensions] = ["Dimensions", "Size", "الأبعاد", "المقاس"],
        [ProductField.ProductUrl] = ["Product URL", "URL", "Product link", "رابط المنتج"],
        [ProductField.ImageReferences] = ["Image", "Images", "Image Src", "Image URL", "Image file", "صور", "الصورة", "صور المنتج", "رابط الصورة"],
        [ProductField.Attributes] = ["Attributes", "Additional attributes", "المواصفات", "خصائص إضافية"]
    }.SelectMany(pair => pair.Value.Select(alias => (Key: Normalize(alias), Field: pair.Key)))
        .Distinct().ToDictionary(pair => pair.Key, pair => pair.Field, StringComparer.Ordinal);

    public static IReadOnlyDictionary<int, ProductField> Suggest(IReadOnlyList<string> headers)
    {
        var found = new Dictionary<int, ProductField>();
        for (var index = 0; index < headers.Count; index++)
        {
            if (Aliases.TryGetValue(Normalize(headers[index]), out var field) && !found.ContainsValue(field))
                found.Add(index, field);
        }
        return found;
    }

    public static int MaxLength(ProductField field) => field switch
    {
        ProductField.Name or ProductField.Category or ProductField.Brand => 240,
        ProductField.Sku or ProductField.Identifier or ProductField.Dimensions => 160,
        ProductField.ProductUrl => 1000,
        ProductField.ImageReferences or ProductField.Attributes or ProductField.Description => 16000,
        _ => 80
    };

    public static IReadOnlyList<string> Validate(IReadOnlyDictionary<ProductField, string> values)
        => ValidationIssues(values).Select(issue => issue.Key).Distinct().ToArray();

    public static IReadOnlyList<(ProductField Field, string Key)> ValidationIssues(IReadOnlyDictionary<ProductField, string> values)
    {
        var issues = new List<(ProductField, string)>();
        if (string.IsNullOrWhiteSpace(values.GetValueOrDefault(ProductField.Name)))
            issues.Add((ProductField.Name, "Project.ProductNameRequired"));
        foreach (var (field, value) in values)
        {
            if (!Enum.IsDefined(field) || field == ProductField.Ignore || value.Length > MaxLength(field) ||
                value.Any(c => char.IsControl(c) && c is not ('\t' or '\r' or '\n')))
            {
                issues.Add((field, "Project.ProductValue"));
                continue;
            }
            if (field is ProductField.Price or ProductField.DiscountedPrice or ProductField.Weight &&
                (!TryNumber(value, out var number) || number < 0)) issues.Add((field, "Project.ProductNumber"));
            if (field == ProductField.Stock && (!TryNumber(value, out var stock) || stock < 0 || stock != decimal.Truncate(stock)))
                issues.Add((field, "Project.ProductStock"));
            if (field == ProductField.ProductUrl && (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var url) ||
                    url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0 || url.Host.Length == 0))
                issues.Add((field, "Project.ProductUrlInvalid"));
        }
        if (TryNumber(values.GetValueOrDefault(ProductField.Price), out var price) &&
            TryNumber(values.GetValueOrDefault(ProductField.DiscountedPrice), out var discounted) && discounted > price)
            issues.Add((ProductField.DiscountedPrice, "Project.ProductDiscount"));
        return issues;
    }

    public static IEnumerable<string> ProductKeys(IReadOnlyDictionary<ProductField, string> values)
    {
        foreach (var field in new[] { ProductField.Sku, ProductField.Identifier, ProductField.Name })
        {
            if (values.GetValueOrDefault(field) is { } value && value.Length <= MaxLength(field) && Normalize(value) is { Length: > 0 } normalized)
                yield return Hash("product|" + normalized);
        }
        foreach (var reference in (values.GetValueOrDefault(ProductField.ImageReferences) ?? "")
            .Split([';', ',', '\n', '\r'], 65, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (reference.Length > 500 || reference.Contains(':')) continue;
            var clean = reference.Replace('\\', '/');
            if (clean.StartsWith("./", StringComparison.Ordinal)) clean = clean[2..];
            if (clean.Split('/').Any(part => part is "" or "." or "..")) continue;
            yield return Hash("file|" + clean.Normalize(NormalizationForm.FormKC).ToUpperInvariant());
        }
    }

    public static IReadOnlyList<string[]> ImageKeys(string path)
    {
        var segments = path.Split('/');
        var name = segments[^1];
        var stem = Path.GetFileNameWithoutExtension(name);
        var exact = new List<string>
        {
            Hash("file|" + path.Normalize(NormalizationForm.FormKC).ToUpperInvariant()),
            Hash("product|" + Normalize(stem))
        };
        if (segments.Length > 1)
            exact.Add(Hash("file|" + name.Normalize(NormalizationForm.FormKC).ToUpperInvariant()));

        var grouped = new List<string>();
        var end = stem.Length;
        while (end > 0 && char.IsAsciiDigit(stem[end - 1])) end--;
        if (end > 1 && end < stem.Length && stem[end - 1] is '-' or '_' or ' ')
            grouped.Add(Hash("product|" + Normalize(stem[..(end - 1)])));
        if (segments.Length > 1)
            grouped.Add(Hash("product|" + Normalize(segments[^2])));
        return [exact.Distinct().ToArray(), grouped.Distinct().ToArray()];
    }

    private static bool TryNumber(string? input, out decimal number)
    {
        var normalized = input?.Trim()
            .Select(c => c switch
            {
                >= '٠' and <= '٩' => (char)('0' + c - '٠'),
                >= '۰' and <= '۹' => (char)('0' + c - '۰'),
                '٫' => '.',
                _ => c
            }).ToArray() ?? [];
        return decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture, out number);
    }

    private static string Normalize(string value)
    {
        var normalized = new StringBuilder(value.Length);
        foreach (var rune in value.Normalize(NormalizationForm.FormKD).EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune) && rune.Value != 0x0640) normalized.Append(Rune.ToUpperInvariant(rune));
        }
        return normalized.ToString();
    }
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
