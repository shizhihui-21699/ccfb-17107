using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// 读取 docProps 三件套（core / app / custom）与关系文件。
/// 这些位置记录了作者、最后保存者、编制软件、公司、模板路径、编辑时长、
/// 自定义 GUID 等，是"清掉文档属性"也常残留的高价值区域。
/// </summary>
internal static class DocPropsExtractor
{
    private static readonly Regex GuidRegex = new(
        @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
        RegexOptions.Compiled);

    public static void Extract(ZipArchive zip, FeatureAccumulator acc, string partPrefix)
    {
        ExtractCore(zip, acc);
        ExtractApp(zip, acc);
        ExtractCustom(zip, acc);
        ExtractRelationshipPaths(zip, acc, partPrefix);
    }

    private static void ExtractCore(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("docProps/core.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();

        var creator = (string?)doc.Descendants(OoXmlNamespaces.Dc + "creator").FirstOrDefault();
        acc.Add(EvidenceChannel.Metadata, "core.creator",
            FeatureNormalizer.PersonName(creator), creator, "docProps/core.xml", hard: true);

        var lastBy = (string?)doc.Descendants(OoXmlNamespaces.Cp + "lastModifiedBy").FirstOrDefault();
        acc.Add(EvidenceChannel.Metadata, "core.lastModifiedBy",
            FeatureNormalizer.PersonName(lastBy), lastBy, "docProps/core.xml", hard: true);

        var revision = (string?)doc.Descendants(OoXmlNamespaces.Cp + "revision").FirstOrDefault();
        acc.Add(EvidenceChannel.Metadata, "core.revision",
            revision?.Trim(), revision, "docProps/core.xml", hard: false);

        var title = (string?)doc.Descendants(OoXmlNamespaces.Dc + "title").FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(title))
            acc.Add(EvidenceChannel.Metadata, "core.title",
                FeatureNormalizer.TextKey(title), title, "docProps/core.xml", hard: false);

        var identifier = (string?)doc.Descendants(OoXmlNamespaces.Dc + "identifier").FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(identifier))
            acc.Add(EvidenceChannel.MachineFingerprint, "core.identifier",
                FeatureNormalizer.GuidLike(identifier), identifier, "docProps/core.xml", hard: true);

        var created = (string?)doc.Descendants(OoXmlNamespaces.Dct + "created").FirstOrDefault();
        var modified = (string?)doc.Descendants(OoXmlNamespaces.Dct + "modified").FirstOrDefault();
        var printed = (string?)doc.Descendants(OoXmlNamespaces.Cp + "lastPrinted").FirstOrDefault();
        AddTiming(acc, "core.created", created);
        AddTiming(acc, "core.modified", modified);
        AddTiming(acc, "core.lastPrinted", printed);
    }

    private static void ExtractApp(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("docProps/app.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();

        string? Val(string local) =>
            (string?)doc.Descendants(OoXmlNamespaces.Ep + local).FirstOrDefault();

        var app = Val("Application");
        acc.Add(EvidenceChannel.Metadata, "app.application",
            app?.Trim().ToLowerInvariant(), app, "docProps/app.xml", hard: false);

        var appVer = Val("AppVersion");
        acc.Add(EvidenceChannel.Metadata, "app.appVersion",
            appVer?.Trim(), appVer, "docProps/app.xml", hard: false);

        var company = Val("Company");
        acc.Add(EvidenceChannel.Metadata, "app.company",
            FeatureNormalizer.PersonName(company), company, "docProps/app.xml", hard: true);

        var manager = Val("Manager");
        acc.Add(EvidenceChannel.Metadata, "app.manager",
            FeatureNormalizer.PersonName(manager), manager, "docProps/app.xml", hard: true);

        // 模板常带本机路径，例如 C:\Users\张三\AppData\...\模板.dotx
        var template = Val("Template");
        acc.Add(EvidenceChannel.MachineFingerprint, "app.template",
            FeatureNormalizer.Path(template), template, "docProps/app.xml", hard: true);

        var totalTime = Val("TotalTime");
        if (!string.IsNullOrWhiteSpace(totalTime))
            acc.Add(EvidenceChannel.Timing, "app.totalTime",
                totalTime.Trim(), totalTime, "docProps/app.xml", hard: false);
    }

    private static void ExtractCustom(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("docProps/custom.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();

        // custom.xml 中每个 property 带 name 属性，值在 vt:* 子元素里
        foreach (var prop in doc.Descendants().Where(e =>
                     e.Attribute("name") is not null && e.HasAttributes))
        {
            var name = prop.Attribute("name")!.Value;
            // 属性元素本身不带文本，文本在其子元素(vt:lpwstr 等)
            var valueEl = prop.Elements().FirstOrDefault();
            var value = valueEl?.Value;
            if (string.IsNullOrWhiteSpace(value)) continue;

            var looksGuid = GuidRegex.IsMatch(value);
            var lowerName = name.ToLowerInvariant();
            // WPS/造价工具常写入内部签名、GUID、授权标识；含 guid 或明显机器/授权语义的按硬标识处理
            var hard = looksGuid ||
                       lowerName.Contains("guid", StringComparison.Ordinal) ||
                       lowerName.Contains("machine", StringComparison.Ordinal) ||
                       lowerName.Contains("computer", StringComparison.Ordinal) ||
                       lowerName.Contains("license", StringComparison.Ordinal) ||
                       lowerName.Contains("授权", StringComparison.Ordinal) ||
                       lowerName.Contains("机器", StringComparison.Ordinal) ||
                       lowerName.Contains("wsp", StringComparison.Ordinal) ||
                       lowerName.Contains("kso", StringComparison.Ordinal);

            var channel = hard ? EvidenceChannel.MachineFingerprint : EvidenceChannel.Metadata;
            var key = looksGuid ? FeatureNormalizer.GuidLike(value) :
                        FeatureNormalizer.TextKey(name + "=" + value);
            acc.Add(channel, "custom." + name, key, value, "docProps/custom.xml", hard);
        }
    }

    /// <summary>
    /// 关系文件里的外部目标常是绝对本机路径（file:///C:/Users/...），
    /// 即使正文属性被清，链接关系仍可能残留编制者目录结构。
    /// </summary>
    private static void ExtractRelationshipPaths(ZipArchive zip, FeatureAccumulator acc, string partPrefix)
    {
        foreach (var relsName in new[]
                 {
                     $"{partPrefix}/_rels/document.xml.rels",
                     $"{partPrefix}/_rels/workbook.xml.rels",
                     "_rels/.rels"
                 })
        {
            var entry = zip.GetEntryCaseInsensitive(relsName);
            if (entry is null) continue;
            var doc = entry.LoadXml();
            foreach (var target in doc.Descendants()
                         .Where(e => e.Attribute("Target") is not null)
                         .Select(e => e.Attribute("Target")!.Value))
            {
                if (!target.Contains("://", StringComparison.Ordinal) &&
                    !target.Contains("\\", StringComparison.Ordinal) &&
                    !target.StartsWith("/", StringComparison.Ordinal))
                    continue; // 仅关注外部/绝对路径，忽略内部部件引用

                acc.Add(EvidenceChannel.MachineFingerprint, "rels.externalTarget",
                    FeatureNormalizer.Path(target), target, relsName, hard: true);
            }
        }
    }

    private static void AddTiming(FeatureAccumulator acc, string type, string? iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return;
        // 统一到 UTC 时间刻度（按小时分桶），避免时区与精确分钟的偶然相同
        if (DateTimeOffset.TryParse(iso, out var dto))
        {
            var utcHour = dto.ToUnixTimeSeconds() / 3600;
            acc.Add(EvidenceChannel.Timing, type,
                utcHour.ToString(), iso, "docProps/core.xml", hard: false);
        }
    }
}

internal static class ZipExtensions
{
    public static ZipArchiveEntry? GetEntryCaseInsensitive(this ZipArchive zip, string name) =>
        zip.Entries.FirstOrDefault(e =>
            e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static XDocument LoadXml(this ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
