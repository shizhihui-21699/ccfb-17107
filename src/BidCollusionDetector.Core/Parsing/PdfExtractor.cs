using System.Text;
using System.Text.RegularExpressions;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// 轻量 PDF 解析（不依赖第三方库，适配内网离线环境）。
/// 关键指纹是 trailer 的 /ID 数组：同一台机器、同一款工具连续生成的 PDF，
/// 其 /ID 往往同源；配合 /Author、/Creator、/Producer、XMP 的 DocumentID 一起用。
/// </summary>
internal static class PdfExtractor
{
    private static readonly Regex TrailerIdRegex = new(
        @"/ID\s*\[\s*<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*\]",
        RegexOptions.Compiled);

    private static readonly Regex DocInfoRegex = new(
        @"/(Author|Creator|Producer|Title|Subject|Company|Manager)\s*" +
        @"(?:\((?<lit>[^)]*)\)|<(?<hex>[0-9A-Fa-f]+)>)",
        RegexOptions.Compiled);

    private static readonly Regex XmpIdRegex = new(
        @"xmp(?:MM)?(?::|MM/)DocumentID>(?:urn:uuid:)?([^<]+)<",
        RegexOptions.Compiled);

    public static (List<ExtractedFeature> features, string text) Extract(byte[] bytes)
    {
        var acc = new FeatureAccumulator();
        // PDF 头与元数据多为单字节编码；以 Latin-1 读取保证字节 1:1，正则只匹配 ASCII 结构
        var raw = Encoding.Latin1.GetString(bytes);

        var idMatch = TrailerIdRegex.Match(raw);
        if (idMatch.Success)
        {
            // 第一元素是文件首次创建时的持久ID，复制/再导出常保持不变，作为硬标识
            var persistent = idMatch.Groups[1].Value.ToLowerInvariant();
            acc.Add(EvidenceChannel.MachineFingerprint, "pdf.id.persistent",
                persistent, persistent, "trailer/ID", hard: true);
            var changing = idMatch.Groups[2].Value.ToLowerInvariant();
            acc.Add(EvidenceChannel.MachineFingerprint, "pdf.id.changing",
                changing, changing, "trailer/ID", hard: false);
        }

        foreach (Match m in DocInfoRegex.Matches(raw))
        {
            var field = m.Groups[1].Value;
            var value = m.Groups["lit"].Success ? m.Groups["lit"].Value : DecodeHex(m.Groups["hex"].Value);
            if (string.IsNullOrWhiteSpace(value)) continue;
            var hard = field is "Author" or "Company" or "Manager";
            var channel = hard ? EvidenceChannel.Metadata : EvidenceChannel.MachineFingerprint;
            var key = hard ? FeatureNormalizer.PersonName(value)
                           : FeatureNormalizer.TextKey(value);
            acc.Add(channel, "pdf." + field, key, value, "document info", hard);
        }

        foreach (Match m in XmpIdRegex.Matches(raw))
        {
            var id = m.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(id))
                acc.Add(EvidenceChannel.MachineFingerprint, "pdf.xmp.documentId",
                    FeatureNormalizer.GuidLike(id), id, "XMP", hard: true);
        }

        return (acc.ToList(), ExtractVisibleText(raw));
    }

    /// <summary>提取括号文本操作符 Tj/TJ 中的可见文字（尽力而为，供文本指纹）。</summary>
    private static string ExtractVisibleText(string raw)
    {
        var sb = new StringBuilder();
        var inText = false;
        foreach (var line in raw.Split('\n'))
        {
            if (line.Contains("BT", StringComparison.Ordinal)) inText = true;
            if (!inText) continue;
            var start = line.IndexOf('(');
            var end = line.LastIndexOf(')');
            if (start >= 0 && end > start)
                sb.Append(line.Substring(start + 1, end - start - 1)).Append(' ');
            if (line.Contains("ET", StringComparison.Ordinal)) inText = false;
        }
        return sb.ToString();
    }

    private static string DecodeHex(string hex)
    {
        if (hex.Length % 2 != 0) return string.Empty;
        try
        {
            var bytes = new byte[hex.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return string.Empty;
        }
    }
}
