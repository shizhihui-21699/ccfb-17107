using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// Word/WPS 文字部件抽取。重点提取三类残留：
/// 1) rsid 会话ID、w14:docId 文档ID——复制文件会原样携带，是强机器/文档指纹；
/// 2) 修订(w:ins/w:del)与批注的作者——即使导出时清了核心属性，正文里的作者仍在；
/// 3) 正文纯文本，供文本指纹使用。
/// </summary>
internal static class WordExtractor
{
    public static string Extract(ZipArchive zip, FeatureAccumulator acc)
    {
        DocPropsExtractor.Extract(zip, acc, "word");
        ExtractSettings(zip, acc);
        ExtractComments(zip, acc);
        ExtractPeople(zip, acc);
        return ExtractDocument(zip, acc);
    }

    private static string ExtractDocument(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("word/document.xml");
        if (entry is null) return string.Empty;
        var doc = entry.LoadXml();
        var (w, w14) = (OoXmlNamespaces.W, OoXmlNamespaces.W14);

        // 文档级 rsid（rsidRoot）与全部段落级 rsid
        foreach (var rsid in doc.Descendants()
                     .Where(e => e.Name == w + "rsidRoot" ||
                                 e.Attribute(w + "rsidR") is not null ||
                                 e.Attribute(w + "rsidRDefault") is not null))
        {
            foreach (var attr in rsid.Attributes().Where(a =>
                         a.Name == w + "rsidRoot" || a.Name == w + "rsidR" ||
                         a.Name == w + "rsidRDefault" || a.Name == w + "rsidP"))
            {
                if (!string.IsNullOrWhiteSpace(attr.Value))
                    acc.Add(EvidenceChannel.MachineFingerprint, "word.rsid",
                        attr.Value.Trim().ToLowerInvariant(), attr.Value,
                        "word/document.xml", hard: true);
            }
        }

        // w14:docId（Word 2010+ 文档唯一ID），复制/另存常保留
        var docId = doc.Descendants(w14 + "docId").FirstOrDefault();
        var docIdVal = docId?.Attribute(w14 + "val")?.Value;
        if (!string.IsNullOrWhiteSpace(docIdVal))
            acc.Add(EvidenceChannel.MachineFingerprint, "word.docId",
                FeatureNormalizer.GuidLike(docIdVal), docIdVal,
                "word/document.xml", hard: true);

        // 修订作者：w:ins / w:del / w:moveFrom / w:moveTo 的 w:author
        foreach (var rev in doc.Descendants().Where(e =>
                     e.Name == w + "ins" || e.Name == w + "del" ||
                     e.Name == w + "moveFrom" || e.Name == w + "moveTo" ||
                     e.Name == w + "rPrChange" || e.Name == w + "pPrChange"))
        {
            var author = rev.Attribute(w + "author")?.Value;
            var date = rev.Attribute(w + "date")?.Value;
            if (!string.IsNullOrWhiteSpace(author))
                acc.Add(EvidenceChannel.Revision, "revision.author",
                    FeatureNormalizer.PersonName(author), author,
                    "word/document.xml", hard: true);
            if (!string.IsNullOrWhiteSpace(date) && DateTimeOffset.TryParse(date, out var dto))
                // 按小时分桶：精确到分钟的相同多属巧合，同小时聚集才有参考价值
                acc.Add(EvidenceChannel.Timing, "revision.date",
                    (dto.ToUnixTimeSeconds() / 3600).ToString(), date,
                    "word/document.xml", hard: false);
        }

        // 正文纯文本：所有 w:t 拼接
        var sb = new StringBuilder();
        foreach (var t in doc.Descendants(w + "t"))
            sb.Append(t.Value).Append(' ');
        return sb.ToString();
    }

    private static void ExtractSettings(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("word/settings.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();
        var (w, w14, w15) = (OoXmlNamespaces.W, OoXmlNamespaces.W14, OoXmlNamespaces.W15);

        foreach (var rsid in doc.Descendants(w + "rsid"))
        {
            var val = rsid.Attribute(w + "val")?.Value;
            if (!string.IsNullOrWhiteSpace(val))
                acc.Add(EvidenceChannel.MachineFingerprint, "word.rsid",
                    val.Trim().ToLowerInvariant(), val, "word/settings.xml", hard: true);
        }

        var docId = doc.Descendants(w14 + "docId").FirstOrDefault()
                    ?? doc.Descendants(w15 + "docId").FirstOrDefault();
        var docIdVal = docId?.Attribute(w14 + "val")?.Value;
        if (!string.IsNullOrWhiteSpace(docIdVal))
            acc.Add(EvidenceChannel.MachineFingerprint, "word.docId",
                FeatureNormalizer.GuidLike(docIdVal), docIdVal,
                "word/settings.xml", hard: true);

        // 附加模板（attachedTemplate）常含本机路径
        var attached = doc.Descendants(w + "attachedTemplate").FirstOrDefault();
        var tpl = attached?.Element(w + "name")?.Attribute(w + "val")?.Value;
        if (!string.IsNullOrWhiteSpace(tpl))
            acc.Add(EvidenceChannel.MachineFingerprint, "word.attachedTemplate",
                FeatureNormalizer.Path(tpl), tpl, "word/settings.xml", hard: true);
    }

    private static void ExtractComments(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("word/comments.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();
        var w = OoXmlNamespaces.W;

        foreach (var comment in doc.Descendants(w + "comment"))
        {
            var author = comment.Attribute(w + "author")?.Value;
            var initials = comment.Attribute(w + "initials")?.Value;
            if (!string.IsNullOrWhiteSpace(author))
                acc.Add(EvidenceChannel.Revision, "comment.author",
                    FeatureNormalizer.PersonName(author), author,
                    "word/comments.xml", hard: true);
            // 批注样式ID（paraId）是模板/复制痕迹
            var paraId = comment.Attribute(w + "paraId")?.Value;
            if (!string.IsNullOrWhiteSpace(paraId))
                acc.Add(EvidenceChannel.Revision, "comment.paraId",
                    paraId.Trim().ToLowerInvariant(), paraId,
                    "word/comments.xml", hard: false);
            if (!string.IsNullOrWhiteSpace(initials))
                acc.Add(EvidenceChannel.Revision, "comment.initials",
                    FeatureNormalizer.PersonName(initials), initials,
                    "word/comments.xml", hard: false);
        }
    }

    /// <summary>word/people.xml 记录参与修订的人员，是修订作者的补充来源。</summary>
    private static void ExtractPeople(ZipArchive zip, FeatureAccumulator acc)
    {
        var entry = zip.GetEntryCaseInsensitive("word/people.xml");
        if (entry is null) return;
        var doc = entry.LoadXml();
        var w = OoXmlNamespaces.W;
        foreach (var person in doc.Descendants(w + "person"))
        {
            var author = person.Attribute(w + "author")?.Value;
            if (!string.IsNullOrWhiteSpace(author))
                acc.Add(EvidenceChannel.Revision, "people.author",
                    FeatureNormalizer.PersonName(author), author,
                    "word/people.xml", hard: true);
        }
    }
}
