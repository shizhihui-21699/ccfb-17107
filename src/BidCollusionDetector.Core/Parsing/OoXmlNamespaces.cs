using System.Xml.Linq;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>OOXML 各命名空间，集中管理避免拼写漂移。</summary>
internal static class OoXmlNamespaces
{
    public static readonly XNamespace Cp = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    public static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    public static readonly XNamespace Dct = "http://purl.org/dc/terms/";
    public static readonly XNamespace Ep = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    public static readonly XNamespace Vt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";
    public static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    public static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    public static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    public static readonly XNamespace X = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
}

/// <summary>特征值标准化：去掉随每次导出变化、无区分价值的噪声，保留可比对的稳定部分。</summary>
internal static class FeatureNormalizer
{
    /// <summary>
    /// 作者/公司名：去空白、去零宽字符、统一小写比较；但 RawValue 保留原文用于举证。
    /// </summary>
    public static string PersonName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var cleaned = new string(raw.Where(c => !char.IsControl(c) && !IsZeroWidth(c)).ToArray());
        return cleaned.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// 路径标准化：统一斜杠、去掉盘符大小写差异；保留用户名目录（这正是关键标识）。
    /// </summary>
    public static string Path(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return raw.Replace('\\', '/').Trim().ToLowerInvariant();
    }

    /// <summary>GUID/大括号/连字符统一，便于比对同一 ID 的不同书写形式。</summary>
    public static string GuidLike(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var s = raw.Replace("{", "").Replace("}", "").Replace("-", "")
            .Replace("(", "").Replace(")", "").Trim().ToLowerInvariant();
        return s;
    }

    /// <summary>对任意文本生成稳定的特征 Key（用于错别字、公式等长文本特征）。</summary>
    public static string TextKey(string raw) =>
        Fingerprinting.TextFingerprint.Normalize(raw);

    private static bool IsZeroWidth(char c) =>
        c is '​' or '‌' or '‍' or '⁠' or '﻿';
}
