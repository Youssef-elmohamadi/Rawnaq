using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using SkiaSharp;

namespace RawnaqQA;

internal static class Pass5Files
{
    public static void Create(string folder)
    {
        Launcher.Stage = "offline intake assets";
        Directory.CreateDirectory(folder);
        Workbook(Path.Combine(folder, "clean.xlsx"));
        File.WriteAllText(Path.Combine(folder, "corrections.csv"),
            "SKU,Name,Price\r\nDUP,\"عطر، ورد, أصلي\",25\r\nDUP,\"عبوة ثانية\",30\r\nBAD,\"عبوة ثالثة\",invalid\r\n", Encoding.UTF8);
        File.WriteAllText(Path.Combine(folder, "conflict.csv"),
            "SKU,Name,Price,ID\r\nONE,First,10,REF1\r\nTWO,Second,20,SHARED\r\nSHARED,Third,30,REF3\r\n");
        Images(folder, "clean", ["QA01", "QA02", "QA03", "QA04"]);
        Images(folder, "conflict", ["ONE", "SHARED", "ORPHAN"]);
        File.WriteAllBytes(Path.Combine(folder, "receipt.png"), Picture(101, receipt: true));
        File.WriteAllBytes(Path.Combine(folder, "extra.png"), Picture(102));
        File.WriteAllText(Path.Combine(folder, "manifest.md"), """
            # ملفات تحقق محلية فقط
            استخدم مشروعًا جديدًا مستقلًا لكل مجموعة. اختر تحسين العنوان فقط. اربط SKU برمز المنتج وName بالاسم وPrice بالسعر وID بمعرّف المنتج.
            - clean.xlsx — اختر Products (الورقة الثانية). أربعة منتجات QA01 حتى QA04 دون DECOY. أضف clean.zip لأربع مطابقات تلقائية.
            - corrections.csv — ثلاثة صفوف. أول اسم عربي يحتوي فاصلة داخل علامات اقتباس. صفا DUP متكرران والثالث بسعر غير صالح.
              غيّر رمز الصف 3 إلى FIXED وسعر الصف 4 إلى 35. تأكد من بقاء الأصل invalid ووجود 3 منتجات صالحة.
            - conflict.csv مع conflict.zip — ثلاثة منتجات. ONE تلقائي، SHARED يتطابق مع معرّف TWO ورمز SHARED، وORPHAN بلا تطابق.
              اربط SHARED يدويًا بمنتج SHARED واربط ORPHAN بمنتج ONE. بدّل الغلاف والترتيب وأعد التحميل قبل التأكيد.
              الصور المنفردة في مجلد كل مجموعة بديل للأرشيف. extra.png صورة مستقلة إضافية اختيارية.
            - receipt.png مرفق وهمي لطلب محلي فقط. لا تدفع ولا تستخدم بيانات حقيقية.
            """, Encoding.UTF8);
    }

    private static void Images(string folder, string group, string[] names)
    {
        var path = Directory.CreateDirectory(Path.Combine(folder, group)).FullName;
        using var zip = ZipFile.Open(path + ".zip", ZipArchiveMode.Create);
        for (var i = 0; i < names.Length; i++)
        {
            var file = names[i] + ".png";
            File.WriteAllBytes(Path.Combine(path, file), Picture((group == "clean" ? 40 : 60) + i));
            zip.CreateEntryFromFile(Path.Combine(path, file), file);
        }
    }

    public static byte[] Picture(int index, bool receipt = false)
    {
        using var bitmap = new SKBitmap(192, 192);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = new SKColor((byte)(index * 7), 90, (byte)(index * 17)), IsAntialias = true };
        if (receipt)
        {
            using var font = new SKFont(SKTypeface.Default, 21);
            canvas.DrawText("QA ONLY", 96, 86, SKTextAlign.Center, font, paint);
            canvas.DrawText("NO PAYMENT", 96, 120, SKTextAlign.Center, font, paint);
        }
        else
        {
            canvas.DrawRoundRect(55, 57, 82, 112, 15, 15, paint);
            canvas.DrawRect(78, 30, 36, 24, paint);
            paint.Color = SKColors.White;
            canvas.DrawCircle(96, 108, 10 + index % 17, paint);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static void Workbook(string path)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Write(string name, XElement root)
        {
            using var stream = zip.CreateEntry(name).Open();
            root.Save(stream);
        }
        XNamespace sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace doc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace types = "http://schemas.openxmlformats.org/package/2006/content-types";
        XElement Link(int id, string type, string target) => new(rel + "Relationship", new XAttribute("Id", $"rId{id}"),
            new XAttribute("Type", $"{doc}/{type}"), new XAttribute("Target", target));
        XElement Part(string name, string type) => new(types + "Override", new XAttribute("PartName", name),
            new XAttribute("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{type}+xml"));
        Write("[Content_Types].xml", new(types + "Types",
            new XElement(types + "Default", new XAttribute("Extension", "rels"),
                new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            Part("/xl/workbook.xml", "sheet.main"), Part("/xl/worksheets/sheet1.xml", "worksheet"),
            Part("/xl/worksheets/sheet2.xml", "worksheet")));
        Write("_rels/.rels", new(rel + "Relationships", Link(1, "officeDocument", "xl/workbook.xml")));
        Write("xl/_rels/workbook.xml.rels", new(rel + "Relationships",
            Link(1, "worksheet", "worksheets/sheet1.xml"), Link(2, "worksheet", "worksheets/sheet2.xml")));
        Write("xl/workbook.xml", new(sheet + "workbook", new XAttribute(XNamespace.Xmlns + "r", doc),
            new XElement(sheet + "sheets", new[] { "Ignore", "Products" }.Select((name, i) =>
                new XElement(sheet + "sheet", new XAttribute("name", name), new XAttribute("sheetId", i + 1),
                    new XAttribute(doc + "id", $"rId{i + 1}"))))));
        XElement Row(int n, params string[] values) => new(sheet + "row", new XAttribute("r", n),
            values.Select((v, i) => new XElement(sheet + "c", new XAttribute("r", $"{(char)('A' + i)}{n}"),
                new XAttribute("t", "inlineStr"), new XElement(sheet + "is", new XElement(sheet + "t", v)))));
        void Sheet(int number, IEnumerable<XElement> rows) => Write($"xl/worksheets/sheet{number}.xml",
            new(sheet + "worksheet", new XElement(sheet + "sheetData", Row(1, "SKU", "Name", "Price"), rows)));
        Sheet(1, [Row(2, "DECOY", "Ignore this row", "1")]);
        Sheet(2, Enumerable.Range(1, 4).Select(i => Row(i + 1, $"QA0{i}", $"منتج {i}", $"{10 * i}")));
    }
}
