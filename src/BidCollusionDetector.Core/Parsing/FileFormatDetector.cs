namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// 按文件签名（magic bytes）识别格式，不信任扩展名——投标平台可能收到改名文件。
/// </summary>
public static class FileFormatDetector
{
    // PK\x03\x04：ZIP 容器（OOXML）
    private static readonly byte[] ZipSig = { 0x50, 0x4B, 0x03, 0x04 };

    // D0 CF 11 E0 A1 B1 1A E1：OLE 复合文档（旧版 .doc/.xls/.wps/.et）
    private static readonly byte[] OleSig =
        { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    // %PDF
    private static readonly byte[] PdfSig = { 0x25, 0x50, 0x44, 0x46 };

    public static DocumentKind Detect(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        var header = new byte[8];
        var read = fs.Read(header, 0, 8);
        if (read < 4) return DocumentKind.Unknown;

        if (StartsWith(header, PdfSig)) return DocumentKind.Pdf;
        if (StartsWith(header, OleSig)) return DetectOleKind(filePath);
        if (StartsWith(header, ZipSig)) return DetectOoxmlKind(filePath);
        return DocumentKind.Unknown;
    }

    private static DocumentKind DetectOoxmlKind(string filePath)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(filePath);
        var entries = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (entries.Contains("word/document.xml")) return DocumentKind.Docx;
        if (entries.Contains("xl/workbook.xml")) return DocumentKind.Xlsx;
        if (entries.Contains("ppt/presentation.xml")) return DocumentKind.Pptx;
        // WPS 导出的无 [Content_Types] 异常包，按常见目录兜底
        if (entries.Any(e => e.StartsWith("word/", StringComparison.OrdinalIgnoreCase))) return DocumentKind.Docx;
        if (entries.Any(e => e.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))) return DocumentKind.Xlsx;
        if (entries.Any(e => e.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase))) return DocumentKind.Pptx;
        return DocumentKind.Unknown;
    }

    private static DocumentKind DetectOleKind(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".xls" or ".et" => DocumentKind.Xls,
            _ => DocumentKind.Doc
        };
    }

    private static bool StartsWith(byte[] data, byte[] sig)
    {
        for (var i = 0; i < sig.Length; i++)
            if (data[i] != sig[i]) return false;
        return true;
    }
}
