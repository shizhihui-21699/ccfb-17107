using System.IO.Compression;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// Excel/WPS 表格部件抽取，聚焦报价表。
/// 同时产出：机器/作者特征、QuoteLine 分项（供结构比对）、
/// 公式与错误单元格（供"同源错漏"比对）、正文文本（供文本指纹）。
/// </summary>
internal static class ExcelExtractor
{
    public sealed record SheetResult(string Text, List<QuoteLine> QuoteLines);

    /// <summary>匹配公式里的单元格引用（如 D3、$E$10、AA2），用于剥离坐标只留公式结构。</summary>
    private static readonly Regex CellRefRegex =
        new(@"\$?[A-Za-z]{1,3}\$?\d+", RegexOptions.Compiled);

    public static SheetResult Extract(ZipArchive zip, FeatureAccumulator acc)
    {
        DocPropsExtractor.Extract(zip, acc, "xl");
        ExtractWorkbook(zip, acc);

        var shared = LoadSharedStrings(zip);
        var sheetEntries = zip.Entries
            .Where(e => e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)
                        && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .ToList();

        var allText = new StringBuilder();
        var quotes = new List<QuoteLine>();
        foreach (var sheet in sheetEntries)
        {
            var (text, lines) = ParseSheet(sheet, shared, acc);
            allText.Append(text).Append(' ');
            quotes.AddRange(lines);
        }
        return new SheetResult(allText.ToString(), quotes);
    }

    private static void ExtractWorkbook(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("xl/workbook.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();
        var x = OoXmlNamespaces.X;

        foreach (var sheet in doc.Descendants(x + "sheet"))
        {
            var name = sheet.Attribute("name")?.Value;
            var state = sheet.Attribute(x + "state")?.Value;
            if (!string.IsNullOrWhiteSpace(name))
                acc.Add(EvidenceChannel.QuoteStructure, "workbook.sheetName",
                    FeatureNormalizer.TextKey(name), name, "xl/workbook.xml", hard: false);
            if (string.Equals(state, "hidden", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state, "veryHidden", StringComparison.OrdinalIgnoreCase))
                acc.Add(EvidenceChannel.QuoteStructure, "workbook.hiddenSheet",
                    FeatureNormalizer.TextKey(name ?? state ?? "hidden"),
                    name ?? state,
                    "xl/workbook.xml", hard: false);
        }
    }

    private static List<string> LoadSharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntryCaseInsensitive("xl/sharedStrings.xml");
        if (entry is null) return new List<string>();
        var doc = entry.LoadXml();
        var x = OoXmlNamespaces.X;
        var result = new List<string>();
        foreach (var si in doc.Descendants(x + "si"))
        {
            // si 内可能是单个 t，也可能是多个 r/t（富文本）
            var text = string.Concat(si.Descendants(x + "t").Select(t => t.Value));
            result.Add(text);
        }
        return result;
    }

    private static SheetResult ParseSheet(ZipArchiveEntry sheet, List<string> shared,
        FeatureAccumulator acc)
    {
        var doc = sheet.LoadXml();
        var x = OoXmlNamespaces.X;
        var text = new StringBuilder();
        var quotes = new List<QuoteLine>();
        var formulas = new HashSet<string>();
        var errors = new HashSet<string>();
        var errorTypes = new HashSet<string>();

        var rows = doc.Descendants(x + "row").ToList();
        string[]? header = null;

        foreach (var row in rows)
        {
            var rowIdx = int.TryParse(row.Attribute("r")?.Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var ri) ? ri : -1;
            var cells = row.Elements(x + "c").ToList();

            // 按单元格引用的列字母回填到固定列下标，避免缺列/稀疏单元格导致与表头错位
            var maxCol = cells.Count == 0 ? 0 : cells.Max(c => ColumnIndex(c.Attribute("r")?.Value)) + 1;
            var values = new string[Math.Max(cells.Count, maxCol)];
            string? firstFormula = null;

            for (var i = 0; i < cells.Count; i++)
            {
                var c = cells[i];
                var type = c.Attribute("t")?.Value;
                var fEl = c.Element(x + "f");
                var vEl = c.Element(x + "v");
                var isEl = c.Element(x + "is");
                var colIdx = ColumnIndex(c.Attribute("r")?.Value);
                if (colIdx < 0) colIdx = i; // 无 r 属性时退回顺序下标

                var raw = ResolveValue(type, vEl, isEl, shared);
                values[colIdx] = raw ?? string.Empty;
                text.Append(raw).Append(' ');

                // 公式（含共享公式的指纹）：比对键剥除行号列号，只保留公式结构，
                // 使不同文件里同构的公式（如 D3*E3 与 D4*E4）能够匹配；原始公式仍留作举证。
                if (fEl is not null && !string.IsNullOrWhiteSpace(fEl.Value))
                {
                    var formula = fEl.Value.Trim();
                    firstFormula ??= formula;
                    var fKey = Fingerprinting.TextFingerprint.Normalize(
                        CellRefRegex.Replace(formula, "CELL"));
                    if (fKey.Length > 0)
                        formulas.Add(fKey);
                }

                // 错误单元格（#DIV/0!、#REF!、#N/A 等）：比对键只保留错误类型，
                // 不绑定具体坐标——两份标书在各自报价表同构位置犯同样错误即为同源错漏。
                if (type == "e" || (raw is not null && raw.StartsWith("#") && raw.EndsWith("!")))
                {
                    var cellRef = c.Attribute("r")?.Value ?? rowIdx.ToString();
                    errors.Add(cellRef + "=" + raw);
                    errorTypes.Add(raw);
                }
            }

            if (header is null && LooksLikeHeader(values))
            {
                header = values;
                continue;
            }
            if (header is not null)
                TryBuildQuoteLine(header, values, firstFormula, rowIdx, quotes);
        }

        foreach (var f in formulas)
            acc.Add(EvidenceChannel.SharedError, "sheet.formula",
                f, f, sheet.FullName, hard: false);
        // 比对键=错误类型（跨文件同构错误可匹配），RawValue 保留含坐标的完整位置信息
        foreach (var et in errorTypes)
            acc.Add(EvidenceChannel.SharedError, "sheet.errorCell",
                Fingerprinting.TextFingerprint.Normalize(et),
                string.Join("; ", errors.Where(e => e.EndsWith("=" + et, StringComparison.Ordinal))),
                sheet.FullName, hard: false);

        return new SheetResult(text.ToString(), quotes);
    }

    private static string? ResolveValue(string? type, XElement? vEl, XElement? isEl,
        List<string> shared)
    {
        switch (type)
        {
            case "s": // 共享字符串索引
                if (vEl is not null && int.TryParse(vEl.Value, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var idx) && idx < shared.Count)
                    return shared[idx];
                return null;
            case "inlineStr":
                return isEl is not null
                    ? string.Concat(isEl.Descendants(OoXmlNamespaces.X + "t").Select(t => t.Value))
                    : null;
            default:
                return vEl?.Value;
        }
    }

    private static bool LooksLikeHeader(string[] values)
    {
        var joined = string.Concat(values);
        // 必须同时具备"编码"列与"名称/单价"列，避免把含"单价"字样的报价数据行误判成表头
        var hasCode = joined.Contains("编码", StringComparison.Ordinal);
        var hasNameOrPrice = joined.Contains("名称", StringComparison.Ordinal) ||
                             joined.Contains("单价", StringComparison.Ordinal);
        // 表头行不应出现可解析数值
        var hasNumeric = values.Any(v =>
            decimal.TryParse(v.Replace(",", ""), NumberStyles.Any,
                CultureInfo.InvariantCulture, out _));
        return hasCode && hasNameOrPrice && !hasNumeric;
    }

    private static void TryBuildQuoteLine(string[] header, string[] values,
        string? formula, int rowIdx, List<QuoteLine> quotes)
    {
        if (values.Length == 0) return;
        var code = FindByHeader(header, values, "编码");
        var name = FindByHeader(header, values, "名称");
        var unit = FindByHeader(header, values, "单位");
        var qty = ParseDecimal(FindByHeader(header, values, "数量"));
        var unitPrice = ParseDecimal(FindByHeader(header, values, "单价"));
        var total = ParseDecimal(FindByHeader(header, values, "合价"))
                    ?? ParseDecimal(FindByHeader(header, values, "总价"));

        // 编码像清单编码（数字为主、长度较长）才认作分项行，避免把说明段落当报价项
        var codeDigits = code.Count(char.IsDigit);
        if (string.IsNullOrWhiteSpace(code) || codeDigits < 6) return;

        quotes.Add(new QuoteLine(
            Code: code.Trim(),
            Name: name ?? string.Empty,
            Unit: unit ?? string.Empty,
            Quantity: qty,
            UnitPrice: unitPrice,
            TotalPrice: total,
            Formula: formula,
            RowIndex: rowIdx));
    }

    private static string FindByHeader(string[] header, string[] values, string keyword)
    {
        for (var i = 0; i < header.Length && i < values.Length; i++)
            if (header[i].Contains(keyword, StringComparison.Ordinal))
                return values[i];
        return string.Empty;
    }

    private static decimal? ParseDecimal(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var cleaned = s.Replace(",", "").Replace("，", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)
            ? d : null;
    }

    /// <summary>把单元格引用（如 "B2"、"AA10"）解析为从 0 开始的列下标；无法解析返回 -1。</summary>
    private static int ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrWhiteSpace(cellRef)) return -1;
        var idx = 0;
        var sawLetter = false;
        foreach (var ch in cellRef)
        {
            if (char.IsLetter(ch))
            {
                sawLetter = true;
                idx = idx * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            }
            else if (sawLetter) break;
        }
        return sawLetter ? idx - 1 : -1;
    }
}
