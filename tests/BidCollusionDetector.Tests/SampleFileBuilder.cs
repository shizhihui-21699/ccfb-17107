using System.IO.Compression;
using System.Text;

namespace BidCollusionDetector.Tests;

/// <summary>
/// 在内存中构造最小但结构真实的 OOXML(docx/xlsx) 与 PDF 文件，
/// 用于端到端验证抽取与判据，不依赖安装 Office。
/// </summary>
public static class SampleFileBuilder
{
    public sealed class DocxOptions
    {
        public string? Creator { get; set; }
        public string? LastModifiedBy { get; set; }
        public string? Company { get; set; }
        public string? Template { get; set; }
        public string? DocId { get; set; }
        public string? Rsid { get; set; }
        public string? RevisionAuthor { get; set; }
        public string? CustomGuid { get; set; }
        public string Body { get; set; } = "默认投标文件正文内容";
        public bool CleanCoreProps { get; set; }
    }

    public static byte[] BuildDocx(DocxOptions o)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.WriteEntry("[Content_Types].xml", ContentTypesDocx);
            zip.WriteEntry("_rels/.rels", RootRelsDocx);
            zip.WriteEntry("word/document.xml", BuildDocumentXml(o));
            zip.WriteEntry("word/settings.xml", BuildSettingsXml(o));
            if (!o.CleanCoreProps)
                zip.WriteEntry("docProps/core.xml", BuildCoreXml(o));
            zip.WriteEntry("docProps/app.xml", BuildAppXml(o));
            if (o.CustomGuid is not null)
                zip.WriteEntry("docProps/custom.xml", BuildCustomXml(o.CustomGuid));
            zip.WriteEntry("word/_rels/document.xml.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"/>");
        }
        return ms.ToArray();
    }

    public sealed class XlsxOptions
    {
        public string? Creator { get; set; }
        public string? Company { get; set; }
        public string? DocId { get; set; }
        public List<QuoteRow> Rows { get; set; } = new();
        public string SharedErrorCell { get; set; } = "B2";
        public string ErrorValue { get; set; } = "#DIV/0!";
        public bool IncludeSameFormula { get; set; } = true;
        public bool IncludeSharedError { get; set; } = true;
    }

    public sealed record QuoteRow(string Code, string Name, string Unit,
        decimal Qty, decimal UnitPrice, decimal Total);

    public static byte[] BuildXlsx(XlsxOptions o)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.WriteEntry("[Content_Types].xml", ContentTypesXlsx);
            zip.WriteEntry("_rels/.rels", RootRelsXlsx);
            zip.WriteEntry("xl/workbook.xml",
                "<?xml version=\"1.0\"?><workbook xmlns=\"" + NsX +
                "\"><sheets><sheet name=\"报价表\" sheetId=\"1\" r:id=\"rId1\" " +
                "xmlns:r=\"" + NsR + "\"/></sheets></workbook>");
            zip.WriteEntry("xl/_rels/workbook.xml.rels",
                "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" Type=\"x\" Target=\"worksheets/sheet1.xml\"/></Relationships>");
            zip.WriteEntry("xl/sharedStrings.xml", BuildSharedStringsXml(o));
            zip.WriteEntry("xl/worksheets/sheet1.xml", BuildSheetXml(o));
            zip.WriteEntry("docProps/core.xml", BuildCoreXml(new DocxOptions
            {
                Creator = o.Creator,
                Company = o.Company
            }));
            zip.WriteEntry("docProps/app.xml", BuildAppXml(new DocxOptions { Company = o.Company }));
            if (o.DocId is not null)
                zip.WriteEntry("docProps/custom.xml", BuildCustomXml(o.DocId));
        }
        return ms.ToArray();
    }

    public static byte[] BuildPdf(string persistentId, string author, string producer)
    {
        var sb = new StringBuilder();
        sb.Append("%PDF-1.7\n");
        sb.Append("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj\n");
        sb.Append("2 0 obj<</Type/Pages/Kids[3 0 R]/Count 1>>endobj\n");
        sb.Append("3 0 obj<</Type/Page/Parent 2 0 R/MediaBox[0 0 612 792]>>endobj\n");
        sb.Append("4 0 obj<</Author(").Append(author).Append(")/Producer(").Append(producer)
          .Append(")>>endobj\n");
        sb.Append("trailer<</Size 5/ID[<").Append(persistentId).Append("><")
          .Append(persistentId).Append(">]>>\n%%EOF");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    // ---------- docx 部件 ----------

    private static string BuildDocumentXml(DocxOptions o)
    {
        var rsidAttr = o.Rsid is null ? "" : $" w:rsidR=\"{o.Rsid}\" w:rsidRDefault=\"{o.Rsid}\"";
        var docId = o.DocId is null ? "" :
            $"<w14:docId w14:val=\"{o.DocId}\" xmlns:w14=\"{NsW14}\"/>";
        var revision = o.RevisionAuthor is null ? "" :
            $"<w:ins w:id=\"1\" w:author=\"{o.RevisionAuthor}\" w:date=\"2026-11-20T10:00:00Z\">" +
            $"<w:r><w:t>修订内容</w:t></w:r></w:ins>";
        return "<?xml version=\"1.0\"?>" +
               $"<w:document xmlns:w=\"{NsW}\">" +
               $"<w:body><w:p{rsidAttr}>{docId}<w:r><w:t>{Escape(o.Body)}</w:t></w:r>" +
               $"{revision}</w:p></w:body></w:document>";
    }

    private static string BuildSettingsXml(DocxOptions o)
    {
        var rsids = o.Rsid is null ? "" :
            $"<w:rsids><w:rsid w:val=\"{o.Rsid}\"/></w:rsids>";
        var docId = o.DocId is null ? "" :
            $"<w14:docId w14:val=\"{o.DocId}\" xmlns:w14=\"{NsW14}\"/>";
        var tpl = o.Template is null ? "" :
            $"<w:attachedTemplate><w:name w:val=\"{Escape(o.Template)}\"/></w:attachedTemplate>";
        return "<?xml version=\"1.0\"?>" +
               $"<w:settings xmlns:w=\"{NsW}\">{rsids}{docId}{tpl}</w:settings>";
    }

    private static string BuildCoreXml(DocxOptions o) =>
        "<?xml version=\"1.0\"?>" +
        "<cp:coreProperties xmlns:cp=\"" + NsCp + "\" xmlns:dc=\"" + NsDc +
        "\" xmlns:dct=\"" + NsDct + "\">" +
        (o.Creator is null ? "" : $"<dc:creator>{Escape(o.Creator)}</dc:creator>") +
        (o.LastModifiedBy is null ? "" :
            $"<cp:lastModifiedBy>{Escape(o.LastModifiedBy)}</cp:lastModifiedBy>") +
        "<dct:created xsi:type=\"dct:W3CDTF\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
        "2026-11-01T08:00:00Z</dct:created>" +
        "</cp:coreProperties>";

    private static string BuildAppXml(DocxOptions o) =>
        "<?xml version=\"1.0\"?>" +
        "<Properties xmlns=\"" + NsEp + "\">" +
        "<Application>WPS 文字</Application><AppVersion>12.1</AppVersion>" +
        (o.Company is null ? "" : $"<Company>{Escape(o.Company)}</Company>") +
        (o.Template is null ? "" : $"<Template>{Escape(o.Template)}</Template>") +
        "</Properties>";

    private static string BuildCustomXml(string guid) =>
        "<?xml version=\"1.0\"?>" +
        "<Properties xmlns=\"" + NsCustom + "\" xmlns:vt=\"" + NsVt + "\">" +
        $"<property fmtid=\"{{00000000-0000-0000-0000-000000000000}}\" pid=\"2\" name=\"_GVSIGN_GUID\">" +
        $"<vt:lpwstr>{Escape(guid)}</vt:lpwstr></property></Properties>";

    // ---------- xlsx 部件 ----------

    private static string BuildSharedStringsXml(XlsxOptions o)
    {
        var strings = new List<string> { "项目编码", "项目名称", "计量单位", "工程量", "综合单价", "合价" };
        strings.AddRange(o.Rows.SelectMany(r => new[] { r.Code, r.Name, r.Unit }));
        var body = string.Concat(strings.Select(s => $"<si><t>{Escape(s)}</t></si>"));
        return "<?xml version=\"1.0\"?>" +
               $"<sst xmlns=\"{NsX}\" count=\"{strings.Count}\" uniqueCount=\"{strings.Count}\">{body}</sst>";
    }

    private static string BuildSheetXml(XlsxOptions o)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\"?>");
        sb.Append($"<worksheet xmlns=\"{NsX}\"><sheetData>");
        // 表头行（引用共享字符串 0..5）
        sb.Append("<row r=\"1\">");
        for (var c = 0; c < 6; c++)
            sb.Append($"<c r=\"{Col(c)}1\" t=\"s\"><v>{c}</v></c>");
        sb.Append("</row>");

        var sstBase = 6;
        for (var i = 0; i < o.Rows.Count; i++)
        {
            var row = o.Rows[i];
            var r = i + 2;
            sb.Append($"<row r=\"{r}\">");
            sb.Append($"<c r=\"A{r}\" t=\"s\"><v>{sstBase + i * 3}</v></c>");
            sb.Append($"<c r=\"B{r}\" t=\"s\"><v>{sstBase + i * 3 + 1}</v></c>");
            sb.Append($"<c r=\"C{r}\" t=\"s\"><v>{sstBase + i * 3 + 2}</v></c>");
            sb.Append($"<c r=\"D{r}\"><v>{row.Qty}</v></c>");
            // E 列单价：首行可放置共享的错误单元格，其余正常
            if (i == 0 && o.IncludeSharedError)
            {
                sb.Append($"<c r=\"E{r}\" t=\"e\"><v>{o.ErrorValue}</v></c>");
            }
            else
            {
                var formula = o.IncludeSameFormula ? $"<f>D{r}*E{r}</f>" : "";
                sb.Append($"<c r=\"E{r}\">{formula}<v>{row.UnitPrice}</v></c>");
            }
            sb.Append($"<c r=\"F{r}\"><v>{row.Total}</v></c>");
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    // ---------- 常量与辅助 ----------

    private const string NsW = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string NsW14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private const string NsX = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsCp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private const string NsDc = "http://purl.org/dc/elements/1.1/";
    private const string NsDct = "http://purl.org/dc/terms/";
    private const string NsEp = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    private const string NsCustom = "http://schemas.openxmlformats.org/officeDocument/2006/custom-properties";
    private const string NsVt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    private const string ContentTypesDocx =
        "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"x\"/><Default Extension=\"xml\" ContentType=\"x\"/>" +
        "<Override PartName=\"/word/document.xml\" ContentType=\"x\"/></Types>";
    private const string RootRelsDocx =
        "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"x\" Target=\"word/document.xml\"/></Relationships>";
    private const string ContentTypesXlsx =
        "<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"x\"/><Default Extension=\"xml\" ContentType=\"x\"/>" +
        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"x\"/></Types>";
    private const string RootRelsXlsx =
        "<?xml version=\"1.0\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"x\" Target=\"xl/workbook.xml\"/></Relationships>";

    private static string Col(int zeroBased) =>
        ((char)('A' + zeroBased)).ToString();

    private static string Escape(string s) =>
        System.Net.WebUtility.HtmlEncode(s);
}

internal static class ZipTestExtensions
{
    public static void WriteEntry(this ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, Encoding.UTF8);
        writer.Write(content);
    }
}
