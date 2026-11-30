using BidCollusionDetector.Core.Fingerprinting;

namespace BidCollusionDetector.Core.Parsing;

/// <summary>
/// 把同一投标人的多个标书文件（技术标 docx、报价表 xlsx、扫描件 pdf 等）
/// 合并为一个逻辑投标文档。比对的主体是"投标人"而非"文件"，
/// 否则同一投标人的多份文件会被当成多个主体，产生重复配对与虚高相似。
/// </summary>
public static class BidderDocumentMerger
{
    public static BidDocument Merge(string bidderName, IReadOnlyList<BidDocument> files)
    {
        if (files.Count == 0)
            throw new ArgumentException("至少需要一份文件", nameof(files));
        if (files.Count == 1)
            return files[0] with { BidderName = bidderName };

        // 特征去重：同一 (通道,类型,Key,来源部件) 只保留一条，来源部件加文件名前缀
        var seenFeature = new HashSet<string>(StringComparer.Ordinal);
        var features = new List<ExtractedFeature>();
        var partHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var quotes = new List<QuoteLine>();
        var body = new System.Text.StringBuilder();
        var orderedHashes = new List<string>();

        foreach (var f in files.OrderBy(x => x.FileName, StringComparer.Ordinal))
        {
            orderedHashes.Add(f.FileHash);
            foreach (var (part, hash) in f.PartHashes)
                partHashes[$"{f.FileName}!{part}"] = hash;

            foreach (var feat in f.Features)
            {
                var dedupKey = $"{feat.Channel}|{feat.FeatureType}|{feat.Key}|{feat.SourcePart}";
                if (seenFeature.Add(dedupKey))
                    features.Add(feat);
            }

            quotes.AddRange(f.QuoteLines);
            if (!string.IsNullOrWhiteSpace(f.BodyText))
                body.Append(f.BodyText).Append(' ');
        }

        // 组合身份哈希：对各文件哈希有序拼接后再哈希，代表该投标人整套标书
        var combinedHash = Hashing.Sha256Hex(string.Join("|", orderedHashes));

        return new BidDocument
        {
            BidderName = bidderName,
            FilePath = string.Join(" ; ", files.Select(x => x.FilePath)),
            FileName = bidderName,
            FileHash = combinedHash,
            FileSizeBytes = files.Sum(x => x.FileSizeBytes),
            Kind = files[0].Kind,
            PartHashes = partHashes,
            Features = features,
            BodyText = body.ToString(),
            QuoteLines = quotes
        };
    }
}
