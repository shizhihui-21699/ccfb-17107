using System.IO.Compression;
using System.Text;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// 单份标书解析入口：识别格式、固化哈希、调度对应抽取器、组装 BidDocument。
/// </summary>
public sealed class DocumentParser
{
    public BidDocument Parse(string filePath, string bidderName)
    {
        var kind = FileFormatDetector.Detect(filePath);
        var fileBytes = File.ReadAllBytes(filePath);
        var fileHash = Hashing.Sha256Hex(fileBytes);

        return kind switch
        {
            DocumentKind.Docx or DocumentKind.Xlsx or DocumentKind.Pptx
                => ParseOoxml(filePath, bidderName, fileHash, fileBytes.Length, kind),
            DocumentKind.Pdf => ParsePdf(filePath, bidderName, fileHash, fileBytes),
            DocumentKind.Doc or DocumentKind.Xls => ParseOle(filePath, bidderName, fileHash, fileBytes, kind),
            _ => new BidDocument
            {
                BidderName = bidderName,
                FilePath = filePath,
                FileName = Path.GetFileName(filePath),
                FileHash = fileHash,
                FileSizeBytes = fileBytes.Length,
                Kind = DocumentKind.Unknown
            }
        };
    }

    private static BidDocument ParseOoxml(string path, string bidder, string fileHash,
        long size, DocumentKind kind)
    {
        var acc = new FeatureAccumulator();
        var partHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        string bodyText = string.Empty;
        var quotes = new List<QuoteLine>();

        using (var fs = File.OpenRead(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false))
        {
            // 固化每个 XML 部件哈希：证据可定位到文档内部具体部件
            foreach (var entry in zip.Entries)
            {
                using var es = entry.Open();
                using var ms = new MemoryStream();
                es.CopyTo(ms);
                partHashes[entry.FullName] = Hashing.Sha256Hex(ms.ToArray());
            }

            if (kind == DocumentKind.Xlsx)
            {
                var result = ExcelExtractor.Extract(zip, acc);
                bodyText = result.Text;
                quotes = result.QuoteLines;
            }
            else if (kind == DocumentKind.Docx)
            {
                bodyText = WordExtractor.Extract(zip, acc);
            }
            else
            {
                // PptX：抽取共享的 docProps；正文指纹价值较低，暂不展开
                DocPropsExtractor.Extract(zip, acc, "ppt");
            }
        }

        return new BidDocument
        {
            BidderName = bidder,
            FilePath = path,
            FileName = Path.GetFileName(path),
            FileHash = fileHash,
            FileSizeBytes = size,
            Kind = kind,
            PartHashes = partHashes,
            Features = acc.ToList(),
            BodyText = bodyText,
            QuoteLines = quotes
        };
    }

    private static BidDocument ParsePdf(string path, string bidder, string fileHash, byte[] bytes)
    {
        var (features, text) = PdfExtractor.Extract(bytes);
        return new BidDocument
        {
            BidderName = bidder,
            FilePath = path,
            FileName = Path.GetFileName(path),
            FileHash = fileHash,
            FileSizeBytes = bytes.Length,
            Kind = DocumentKind.Pdf,
            Features = features,
            BodyText = text
        };
    }

    /// <summary>
    /// OLE（旧版 .doc/.xls/.wps/.et）兜底：在 SummaryInformation 流的字节区域
    /// 做模式匹配，尽量回收作者/公司/编制软件等字符串。完整结构化解析建议在
    /// 生产环境接入 OpenMcdf 等专用库，此处保证不依赖外部组件即可运行。
    /// </summary>
    private static BidDocument ParseOle(string path, string bidder, string fileHash,
        byte[] bytes, DocumentKind kind)
    {
        var acc = new FeatureAccumulator();
        // UTF-16LE 与 ASCII 两种编码都扫描，覆盖新旧 SummaryInformation 存储
        foreach (var s in ExtractAsciiStrings(bytes, 6))
        {
            if (LooksLikeAuthoringString(s))
                acc.Add(EvidenceChannel.Metadata, "ole.string",
                    FeatureNormalizer.PersonName(s), s, "OLE stream", hard: false);
        }
        foreach (var s in ExtractUtf16Strings(bytes, 4))
        {
            if (LooksLikeAuthoringString(s))
                acc.Add(EvidenceChannel.Metadata, "ole.string.utf16",
                    FeatureNormalizer.PersonName(s), s, "OLE stream", hard: false);
        }

        return new BidDocument
        {
            BidderName = bidder,
            FilePath = path,
            FileName = Path.GetFileName(path),
            FileHash = fileHash,
            FileSizeBytes = bytes.Length,
            Kind = kind,
            Features = acc.ToList()
        };
    }

    private static IEnumerable<string> ExtractAsciiStrings(byte[] bytes, int minLen)
    {
        var sb = new StringBuilder();
        foreach (var b in bytes)
        {
            if (b >= 0x20 && b < 0x7F) { sb.Append((char)b); continue; }
            if (sb.Length >= minLen) yield return sb.ToString();
            sb.Clear();
        }
        if (sb.Length >= minLen) yield return sb.ToString();
    }

    private static IEnumerable<string> ExtractUtf16Strings(byte[] bytes, int minChars)
    {
        var sb = new StringBuilder();
        for (var i = 0; i + 1 < bytes.Length; i += 2)
        {
            var c = (char)(bytes[i] | (bytes[i + 1] << 8));
            if (c >= 0x20 && c < 0x7F) { sb.Append(c); continue; }
            if (sb.Length >= minChars) yield return sb.ToString();
            sb.Clear();
        }
    }

    private static bool LooksLikeAuthoringString(string s)
    {
        if (s.Length < 4 || s.Length > 120) return false;
        var lower = s.ToLowerInvariant();
        return lower.Contains("microsoft", StringComparison.Ordinal) ||
               lower.Contains("wps", StringComparison.Ordinal) ||
               lower.Contains("kingsoft", StringComparison.Ordinal) ||
               lower.Contains("word", StringComparison.Ordinal) ||
               lower.Contains("excel", StringComparison.Ordinal) ||
               lower.Contains("users\\", StringComparison.Ordinal) ||
               lower.Contains("users/", StringComparison.Ordinal);
    }
}
