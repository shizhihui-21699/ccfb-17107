namespace BidCollusionDetector.Core;

/// <summary>
/// 两份标书之间的一次具体匹配。保留原始值与来源部件，
/// 供稽查人员回溯到文档内部具体位置（证据可复核，而非黑盒打分）。
/// </summary>
public sealed record MatchFinding
{
    public required EvidenceChannel Channel { get; init; }
    public required string FeatureType { get; init; }
    public required string SharedKey { get; init; }
    public required string BidderARawValue { get; init; }
    public required string BidderBRawValue { get; init; }
    public required string SourcePartA { get; init; }
    public required string SourcePartB { get; init; }
    public required bool IsHardIdentifier { get; init; }

    /// <summary>该次匹配的贡献权重；硬标识为固定权重，内容类经 IDF 折减。</summary>
    public required double Weight { get; init; }

    /// <summary>该特征在全部投标人间的文档频率（几家中标含此值），用于解释 IDF。</summary>
    public required int DocumentFrequency { get; init; }
}

/// <summary>一对投标人的比对结论。</summary>
public sealed record PairReport
{
    public required string BidderA { get; init; }
    public required string BidderB { get; init; }
    public required RiskLevel RiskLevel { get; init; }
    public required double TotalScore { get; init; }
    public required IReadOnlyList<MatchFinding> Findings { get; init; }

    /// <summary>命中的 A 类硬标识类型，去重，便于快速核查。</summary>
    public IReadOnlyList<string> HardHits =>
        Findings.Where(f => f.IsHardIdentifier).Select(f => f.FeatureType).Distinct().ToList();

    /// <summary>本次比对覆盖了哪些独立通道（防止单一通道凑分）。</summary>
    public IReadOnlyList<EvidenceChannel> HitChannels =>
        Findings.Select(f => f.Channel).Distinct().ToList();
}

/// <summary>一次开标批次的完整分析报告。</summary>
public sealed record AnalysisReport
{
    public required string ProjectId { get; init; }
    public required DateTimeOffset AnalyzedAt { get; init; }
    public required int BidderCount { get; init; }
    public required IReadOnlyList<PairReport> Pairs { get; init; }

    /// <summary>涉嫌串通的团伙（并查集合并强关联对后得到的连通分量）。</summary>
    public required IReadOnlyList<List<string>> SuspectClusters { get; init; }
}
