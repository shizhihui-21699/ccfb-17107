namespace BidCollusionDetector.Core;

/// <summary>
/// 一份标书的采集结果。FileHash 为整个文件的 SHA-256，
/// 用于电子数据证据链（可溯源、防篡改）；PartHashes 为 OOXML 各内部部件的哈希。
/// </summary>
public sealed record BidDocument
{
    public required string BidderName { get; init; }
    public required string FilePath { get; init; }
    public required string FileName { get; init; }
    public required string FileHash { get; init; }
    public long FileSizeBytes { get; init; }
    public DocumentKind Kind { get; init; }

    /// <summary>OOXML 内部相对路径 -> 该部件 SHA-256；PDF/OLE 可为空。</summary>
    public IReadOnlyDictionary<string, string> PartHashes { get; init; }
        = new Dictionary<string, string>();

    /// <summary>全部抽取特征，按通道分组。</summary>
    public IReadOnlyList<ExtractedFeature> Features { get; init; }
        = Array.Empty<ExtractedFeature>();

    /// <summary>正文纯文本（用于文本指纹），可能为空。</summary>
    public string BodyText { get; init; } = string.Empty;

    /// <summary>报价分项清单（编码 -> 行），仅报价类文档有值。</summary>
    public IReadOnlyList<QuoteLine> QuoteLines { get; init; }
        = Array.Empty<QuoteLine>();
}

/// <summary>报价表中的一行分项。Code 为清单项编码（对齐主键）。</summary>
public sealed record QuoteLine(
    string Code,
    string Name,
    string Unit,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal? TotalPrice,
    string? Formula,
    int RowIndex);

/// <summary>
/// 一条抽取特征。Key 是标准化后的特征值（同名作者、同GUID、同模板路径等），
/// 两份标书 Key 相等即构成一次匹配。IsHardIdentifier=true 表示该特征为
/// 机器/作者硬标识（A类），不做 IDF 折减。
/// </summary>
public sealed record ExtractedFeature
{
    public required EvidenceChannel Channel { get; init; }
    public required string FeatureType { get; init; }
    public required string Key { get; init; }
    public required string RawValue { get; init; }
    public required string SourcePart { get; init; }
    public bool IsHardIdentifier { get; init; }
}
