using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Rawnaq.Infrastructure.Projects;

internal sealed record SourceRow(long Number, string[] Cells, IReadOnlySet<int> Formulas);

internal sealed class CatalogReader : IDisposable
{
    private const int MaxColumns = 128;
    private const int MaxCell = 16000;
    private const int MaxRow = 128000;
    private readonly Stream source;
    private readonly IntakeLimits limits;
    private readonly ZipArchive? zip;
    private readonly List<(string Label, string Path)> sheets = [];
    private FileStream? sharedValues;
    private FileStream? sharedOffsets;
    private int shareCount;

    internal CatalogReader(Stream source, string name, IntakeLimits limits)
    {
        this.source = source;
        this.limits = limits;
        if (name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            sheets.Add(("CSV", ""));
            return;
        }
        zip = ImportFiles.OpenZip(source, limits);
        try
        {
            using var types = Xml("[Content_Types].xml");
            var isWorkbook = false;
            while (types.Read())
            {
                if (types.NodeType != XmlNodeType.Element) continue;
                var type = types.GetAttribute("ContentType") ?? "";
                if (type.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) ||
                    type.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))
                    throw new IntakeException("Project.WorkbookFormat");
                isWorkbook |= types.GetAttribute("PartName") == "/xl/workbook.xml" &&
                    type == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
            }
            if (!isWorkbook || zip.Entries.Any(entry => entry.Name.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)))
                throw new IntakeException("Project.WorkbookFormat");

            var paths = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var relations = Xml("xl/_rels/workbook.xml.rels"))
            {
                while (relations.Read())
                {
                    if (relations.NodeType != XmlNodeType.Element || relations.LocalName != "Relationship" ||
                        relations.GetAttribute("TargetMode") == "External" ||
                        relations.GetAttribute("Type")?.EndsWith("/worksheet", StringComparison.Ordinal) != true ||
                        relations.GetAttribute("Id") is not { } id || relations.GetAttribute("Target") is not { } target) continue;
                    var path = target.StartsWith('/') ? target[1..] : "xl/" + target;
                    if (!ImportFiles.SafePath(path) || !path.StartsWith("xl/", StringComparison.Ordinal) ||
                        !paths.TryAdd(id, path)) throw new IntakeException("Project.WorkbookFormat");
                }
            }

            using var workbook = Xml("xl/workbook.xml");
            while (workbook.Read())
            {
                if (workbook.NodeType != XmlNodeType.Element || workbook.LocalName != "sheet") continue;
                var id = workbook.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships") ??
                    workbook.GetAttribute("id", "http://purl.oclc.org/ooxml/officeDocument/relationships");
                if (id is not null && paths.TryGetValue(id, out var path))
                {
                    var label = workbook.GetAttribute("name");
                    if (label is null || label.Length is < 1 or > 100 || sheets.Count >= 100)
                        throw new IntakeException("Project.WorkbookFormat");
                    sheets.Add((label, path));
                }
            }
            if (sheets.Count == 0) throw new IntakeException("Project.WorkbookFormat");
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    internal IReadOnlyList<string> Sheets => sheets.Select(sheet => sheet.Label).ToArray();

    internal IEnumerable<SourceRow> Rows(int sheet, CancellationToken token)
    {
        if ((uint)sheet >= sheets.Count) throw new IntakeException("Project.SheetInvalid");
        var rows = zip is null ? Csv() : WorkbookRows(sheets[sheet].Path, token);
        var count = 0;
        foreach (var row in rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.Cells.All(string.IsNullOrWhiteSpace) && row.Formulas.Count == 0) continue;
            if (++count > limits.Products + 1) throw new IntakeException("Project.RowLimit");
            yield return row;
        }
    }

    private XmlReader Xml(string path)
    {
        var entry = zip?.GetEntry(path) ?? throw new IntakeException("Project.WorkbookFormat");
        return XmlReader.Create(entry.Open(), new XmlReaderSettings
        {
            CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = limits.ExpandedBytes
        });
    }

    private IEnumerable<SourceRow> WorkbookRows(string path, CancellationToken token)
    {
        if (zip!.GetEntry("xl/sharedStrings.xml") is not null && sharedValues is null) ReadShared(token);
        using var xml = Xml(path);
        xml.MoveToContent();
        if (xml.LocalName != "worksheet" || xml.NamespaceURI is not ("http://schemas.openxmlformats.org/spreadsheetml/2006/main" or
            "http://purl.oclc.org/ooxml/spreadsheetml/main")) throw new IntakeException("Project.WorkbookFormat");
        long previousRow = 0;
        while (xml.Read())
        {
            token.ThrowIfCancellationRequested();
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "row") continue;
            long.TryParse(xml.GetAttribute("r"), NumberStyles.None, CultureInfo.InvariantCulture, out var number);
            if (number == 0) number = previousRow + 1;
            if (number <= previousRow || number > 1_048_576) throw new IntakeException("Project.WorkbookFormat");
            previousRow = number;
            using var row = xml.ReadSubtree();
            var values = new List<string>();
            var formulas = new HashSet<int>();
            var length = 0;
            while (row.Read())
            {
                if (row.NodeType != XmlNodeType.Element || row.LocalName != "c") continue;
                var index = Column(row.GetAttribute("r"), values.Count);
                if (index < values.Count || index >= MaxColumns) throw new IntakeException("Project.ColumnLimit");
                var cellType = row.GetAttribute("t");
                using var cell = row.ReadSubtree();
                var value = Cell(cell, out var formula);
                if (formula) formulas.Add(index);
                if (!formula && cellType == "s") value = Shared(value);
                length += value.Length;
                if (length > MaxRow) throw new IntakeException("Project.RowSize");
                while (values.Count < index) values.Add("");
                values.Add(value);
            }
            yield return new(number, values.ToArray(), formulas);
        }
    }

    private static int Column(string? reference, int next)
    {
        if (string.IsNullOrEmpty(reference)) return next;
        var column = 0;
        foreach (var letter in reference)
        {
            if (letter is < 'A' or > 'Z') break;
            column = column * 26 + letter - 'A' + 1;
            if (column > MaxColumns) throw new IntakeException("Project.ColumnLimit");
        }
        return column - 1;
    }

    private static string Cell(XmlReader xml, out bool formula)
    {
        formula = false;
        var buffer = new StringBuilder();
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName is not ("f" or "v" or "t")) continue;
            if (xml.LocalName == "f")
            {
                formula = true;
                buffer.Clear().Append('=');
            }
            else if (formula) continue;
            using var text = xml.ReadSubtree();
            ReadText(text, buffer);
        }
        return buffer.ToString();
    }

    private static void ReadText(XmlReader text, StringBuilder value)
    {
        var chars = new char[1024];
        while (text.Read())
        {
            if (text.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace)) continue;
            int read;
            while ((read = text.ReadValueChunk(chars, 0, chars.Length)) != 0)
            {
                if (value.Length + read > MaxCell) throw new IntakeException("Project.RowSize");
                value.Append(chars, 0, read);
            }
        }
    }

    private void ReadShared(CancellationToken token)
    {
        sharedValues = ImportFiles.Temporary();
        sharedOffsets = ImportFiles.Temporary();
        using var xml = Xml("xl/sharedStrings.xml");
        using var offsets = new BinaryWriter(sharedOffsets, Encoding.UTF8, leaveOpen: true);
        using var values = new BinaryWriter(sharedValues, Encoding.UTF8, leaveOpen: true);
        while (xml.Read())
        {
            token.ThrowIfCancellationRequested();
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "si") continue;
            if (++shareCount > 2_000_000) throw new IntakeException("Project.WorkbookFormat");
            using var element = xml.ReadSubtree();
            offsets.Write(sharedValues.Position);
            values.Write(Cell(element, out _));
        }
    }

    private string Shared(string index)
    {
        if (sharedOffsets is null || sharedValues is null ||
            !int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out var position) ||
            position < 0 || position >= shareCount) throw new IntakeException("Project.WorkbookFormat");
        using var offsets = new BinaryReader(sharedOffsets, Encoding.UTF8, leaveOpen: true);
        using var values = new BinaryReader(sharedValues, Encoding.UTF8, leaveOpen: true);
        sharedOffsets.Position = position * sizeof(long);
        sharedValues.Position = offsets.ReadInt64();
        return values.ReadString();
    }

    private StreamReader CsvStream()
    {
        source.Position = 0;
        Span<byte> prefix = stackalloc byte[3];
        var count = source.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        Encoding encoding = new UTF8Encoding(false, true);
        source.Position = 0;
        if (count >= 3 && prefix.SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf })) source.Position = 3;
        else if (count >= 2 && prefix[0] == 0xff && prefix[1] == 0xfe)
        {
            encoding = new UnicodeEncoding(false, false, true);
            source.Position = 2;
        }
        else if (count >= 2 && prefix[0] == 0xfe && prefix[1] == 0xff)
        {
            encoding = new UnicodeEncoding(true, false, true);
            source.Position = 2;
        }
        return new StreamReader(source, encoding, detectEncodingFromByteOrderMarks: false, bufferSize: 8192, leaveOpen: true);
    }

    private char Separator()
    {
        using var reader = CsvStream();
        var counts = new Dictionary<char, int> { [','] = 0, [';'] = 0, ['\t'] = 0 };
        var quoted = false;
        var content = false;
        for (var length = 0; length < MaxRow; length++)
        {
            var next = reader.Read();
            if (next < 0) break;
            var character = (char)next;
            if (character == '"') quoted = !quoted;
            if (quoted) continue;
            if (character is '\r' or '\n' && content) break;
            if (counts.ContainsKey(character)) counts[character]++;
            if (!char.IsWhiteSpace(character)) content = true;
        }
        return counts.MaxBy(pair => pair.Value).Key;
    }

    private IEnumerable<SourceRow> Csv()
    {
        var delimiter = Separator();
        using var reader = CsvStream();
        var fields = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var closed = false;
        var rowSize = 0;
        long row = 1;
        while (true)
        {
            var next = reader.Read();
            if (next < 0 && quoted) throw new IntakeException("Project.CsvFormat");
            if (next < 0 && rowSize == 0) yield break;
            if (++rowSize > MaxRow) throw new IntakeException("Project.RowSize");
            var character = (char)next;
            if (quoted)
            {
                if (character == '"' && reader.Peek() == '"') reader.Read();
                else if (character == '"')
                {
                    quoted = false;
                    closed = true;
                    continue;
                }
            }
            else if (next < 0 || character == delimiter || character is '\r' or '\n')
            {
                fields.Add(cell.ToString());
                if (fields.Count > MaxColumns) throw new IntakeException("Project.ColumnLimit");
                cell.Clear();
                closed = false;
                if (character == delimiter) continue;
                if (character == '\r' && reader.Peek() == '\n') reader.Read();
                yield return new(row++, fields.ToArray(), new HashSet<int>());
                fields.Clear();
                rowSize = 0;
                if (next < 0) yield break;
                continue;
            }
            else if (character == '"' && cell.Length == 0 && !closed)
            {
                quoted = true;
                continue;
            }
            else if (closed || character == '"') throw new IntakeException("Project.CsvFormat");

            if (character == '\0') throw new IntakeException("Project.CsvFormat");
            cell.Append(character);
            if (cell.Length > MaxCell) throw new IntakeException("Project.RowSize");
        }
    }

    public void Dispose()
    {
        sharedValues?.Dispose();
        sharedOffsets?.Dispose();
        zip?.Dispose();
    }
}
