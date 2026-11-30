namespace BidCollusionDetector.Core.Analysis;

/// <summary>
/// 判据权重与阈值。集中配置，便于按平台历史数据回测后调参。
/// 设计原则：
/// - 硬标识(A类)给固定高权重且不做 IDF 折减——同作者/同机器/同文档ID本身即异常；
/// - 内容类(B/C)经 IDF 折减，模板共性（多数投标人都有）权重被压到接近 0；
/// - 任一 A 类命中直接高风险，避免被"整体相似度不高"掩盖。
/// </summary>
public sealed class DetectionPolicy
{
    /// <summary>特征类型 -> 基础权重。未列出的类型按所属通道默认权重。</summary>
    public IReadOnlyDictionary<string, double> FeatureWeights { get; init; } =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            // A 类硬标识：单一命中即应立案核查
            ["core.creator"] = 10,
            ["core.lastModifiedBy"] = 10,
            ["core.identifier"] = 12,
            ["app.company"] = 8,
            ["app.manager"] = 8,
            ["app.template"] = 9,          // 含本机用户路径的模板
            ["word.docId"] = 12,
            ["word.rsid"] = 11,
            ["word.attachedTemplate"] = 9,
            ["rels.externalTarget"] = 8,
            ["pdf.id.persistent"] = 12,
            ["pdf.xmp.documentId"] = 11,
            ["revision.author"] = 10,
            ["comment.author"] = 10,
            ["people.author"] = 10,

            // B 类内容证据（再经 IDF 折减）
            ["sheet.errorCell"] = 7,       // 相同位置相同错误，区分度极高
            ["sheet.formula"] = 3,
            ["custom.*"] = 4
        };

    /// <summary>通道默认权重（特征类型未单独配置时使用）。</summary>
    public IReadOnlyDictionary<EvidenceChannel, double> ChannelWeights { get; init; }
        = new Dictionary<EvidenceChannel, double>
        {
            [EvidenceChannel.Metadata] = 4,
            [EvidenceChannel.MachineFingerprint] = 8,
            [EvidenceChannel.Revision] = 7,
            [EvidenceChannel.ContentFingerprint] = 5,
            [EvidenceChannel.QuoteStructure] = 5,
            [EvidenceChannel.SharedError] = 6,
            [EvidenceChannel.EmbeddedObject] = 2,
            [EvidenceChannel.Timing] = 1.5
        };

    /// <summary>某特征若出现在超过该比例的标书中，视为模板共性，不计入串标证据。</summary>
    public double TemplateFrequencyRatio { get; init; } = 0.8;

    /// <summary>
    /// 同源错漏特征类型（错误单元格、同构公式）：按"稀有性赋权"而非普通 IDF 处理。
    /// </summary>
    public IReadOnlySet<string> FrequencyExemptTypes { get; init; }
        = new HashSet<string>(StringComparer.Ordinal)
        {
            "sheet.errorCell",
            "sheet.formula"
        };

    /// <summary>
    /// 同源错漏判定为"模板自带"所需的最小家数。占比再高，若涉及家数不足此值，
    /// 仍视为少数同源（例如 2 家标书犯同一个错就是强串标信号，而非模板问题）。
    /// </summary>
    public int MinBiddersForTemplateError { get; init; } = 4;

    /// <summary>
    /// 唯一性硬标识：文档/机器级 ID 与本机路径，正常独立投标不可能在多家间相同。
    /// 此类特征即使全员相同（极端情况）仍按硬标识处理。
    /// </summary>
    public IReadOnlySet<string> UniqueIdentifierTypes { get; init; }
        = new HashSet<string>(StringComparer.Ordinal)
        {
            "core.identifier",
            "word.docId",
            "word.rsid",
            "word.attachedTemplate",
            "app.template",
            "rels.externalTarget",
            "pdf.id.persistent",
            "pdf.xmp.documentId"
        };

    /// <summary>
    /// 可批量默认的"作者类"标识：作者、公司、经理、修订作者等。
    /// 造价软件可能批量写入同一个默认值，故高频出现时降级为普通内容证据，
    /// 只有在少数标书间相同时才保持硬标识权重（符合"少数同源"的串标特征）。
    /// </summary>
    public IReadOnlySet<string> BatchableIdentityTypes { get; init; }
        = new HashSet<string>(StringComparer.Ordinal)
        {
            "core.creator",
            "core.lastModifiedBy",
            "app.company",
            "app.manager"
        };

    /// <summary>正文 SimHash 海明相似度阈值，超过才计一次内容雷同。</summary>
    public double TextSimilarityThreshold { get; init; } = 0.82;

    /// <summary>报价单价完全一致的项，在两家报价项中的占比阈值。</summary>
    public double QuotePriceAgreementRatio { get; init; } = 0.85;

    /// <summary>中风险：总分阈值。</summary>
    public double MediumScoreThreshold { get; init; } = 12;

    /// <summary>高风险：无硬标识时，仅凭内容证据累计所需的分数。</summary>
    public double HighScoreWithoutHardThreshold { get; init; } = 25;

    /// <summary>中风险至少需要的独立通道数（防止单一弱通道凑分）。</summary>
    public int MinIndependentChannelsForMedium { get; init; } = 2;

    public static DetectionPolicy Default => new();
}
