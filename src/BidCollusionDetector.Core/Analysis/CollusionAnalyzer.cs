using BidCollusionDetector.Core.Fingerprinting;

namespace BidCollusionDetector.Core.Analysis;

/// <summary>
/// 串标识别主流程。对一个开标批次的全部标书：
/// 1) 统计每个特征的文档频率，计算 IDF 以压制招标模板/同款造价软件造成的共性；
/// 2) 两两比对，汇总硬标识匹配、内容指纹、报价结构、同源错漏；
/// 3) 按判据定级，并把强关联对聚类成涉嫌团伙。
/// </summary>
public sealed class CollusionAnalyzer
{
    private readonly DetectionPolicy _policy;

    public CollusionAnalyzer(DetectionPolicy? policy = null) =>
        _policy = policy ?? DetectionPolicy.Default;

    public AnalysisReport Analyze(string projectId, IReadOnlyList<BidDocument> docs)
    {
        // 预计算文本指纹（SimHash 与 bigram），避免两两比对时重复计算
        var textSig = BuildTextSignatures(docs);

        // 特征文档频率：(通道, 类型, Key) -> 含该特征的标书数
        var docFreq = ComputeDocumentFrequency(docs);
        var n = docs.Count;

        var pairs = new List<PairReport>();
        var strongLinks = new DisjointSet();
        foreach (var d in docs) strongLinks.Add(d.BidderName);

        for (var i = 0; i < docs.Count; i++)
        {
            for (var j = i + 1; j < docs.Count; j++)
            {
                var pair = AnalyzePair(docs[i], docs[j], docFreq, n, textSig);
                pairs.Add(pair);
                if (pair.RiskLevel is RiskLevel.High or RiskLevel.Medium)
                    strongLinks.Union(pair.BidderA, pair.BidderB);
            }
        }

        return new AnalysisReport
        {
            ProjectId = projectId,
            AnalyzedAt = DateTimeOffset.UtcNow,
            BidderCount = docs.Count,
            Pairs = pairs.OrderByDescending(p => p.TotalScore).ToList(),
            SuspectClusters = strongLinks.Components()
        };
    }

    private Dictionary<string, TextSignature> BuildTextSignatures(IReadOnlyList<BidDocument> docs)
    {
        var result = new Dictionary<string, TextSignature>(StringComparer.Ordinal);
        foreach (var d in docs)
        {
            var norm = TextFingerprint.Normalize(d.BodyText);
            var grams = TextFingerprint.Bigrams(norm);
            result[d.BidderName] = new TextSignature(
                TextFingerprint.SimHash64(grams),
                grams,
                TextFingerprint.MinHash(grams.ToHashSet()));
        }
        return result;
    }

    private static Dictionary<string, int> ComputeDocumentFrequency(IReadOnlyList<BidDocument> docs)
    {
        var freq = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in docs)
        {
            // 同一标书中同一特征只计一次
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in d.Features)
            {
                var k = FeatureKey(f);
                if (seen.Add(k))
                    freq[k] = freq.TryGetValue(k, out var c) ? c + 1 : 1;
            }
        }
        return freq;
    }

    private static string FeatureKey(ExtractedFeature f) =>
        f.Channel + "|" + f.FeatureType + "|" + f.Key;

    private PairReport AnalyzePair(BidDocument a, BidDocument b,
        Dictionary<string, int> docFreq, int totalDocs,
        Dictionary<string, TextSignature> textSig)
    {
        var findings = new List<MatchFinding>();

        MatchFeatures(a, b, docFreq, totalDocs, findings);
        MatchText(a, b, textSig, findings);
        MatchQuotes(a, b, findings);

        var total = findings.Sum(f => f.Weight);
        var level = DecideLevel(findings, total);
        return new PairReport
        {
            BidderA = a.BidderName,
            BidderB = b.BidderName,
            RiskLevel = level,
            TotalScore = Math.Round(total, 2),
            Findings = findings
        };
    }

    private void MatchFeatures(BidDocument a, BidDocument b,
        Dictionary<string, int> docFreq, int totalDocs, List<MatchFinding> findings)
    {
        var mapB = b.Features
            .GroupBy(FeatureKey)
            .ToDictionary(g => g.Key, g => g.First());

        var matchedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fa in a.Features)
        {
            var key = FeatureKey(fa);
            if (!matchedKeys.Add(key)) continue;
            if (!mapB.TryGetValue(key, out var fb)) continue;

            var df = docFreq.TryGetValue(key, out var f) ? f : totalDocs;
            var frequencyRatio = (double)df / totalDocs;
            var frequencyExempt = _policy.FrequencyExemptTypes.Contains(fa.FeatureType);

            // 同源错漏采用"稀有性赋权"：只有少数标书共有的错误/同构公式才算同源铁证。
            // 同时满足"涉及家数足够多"且"全员一致"才判定为模板/软件自带而丢弃——
            // 小批次（如仅 2~3 家）里的全员共有，恰恰是串标而非模板。
            if (frequencyExempt &&
                df >= totalDocs &&
                df >= _policy.MinBiddersForTemplateError)
                continue;

            // 普通内容类模板共性：绝大多数标书都有的特征，不具区分度，直接跳过
            if (!fa.IsHardIdentifier && !frequencyExempt &&
                frequencyRatio >= _policy.TemplateFrequencyRatio)
                continue;

            // 硬标识分三类处理：
            //  1) 唯一性 ID/路径：任何情况下都按硬标识；
            //  2) 可批量默认的文档属性（作者/公司）：仅当少数标书间相同时才保持硬标识，
            //     全员一致视为软件默认值而降级；
            //  3) 其它硬标识（如正文修订/批注作者）：人工痕迹，始终按硬标识。
            bool treatAsHard;
            if (!fa.IsHardIdentifier)
            {
                treatAsHard = false;
            }
            else if (_policy.UniqueIdentifierTypes.Contains(fa.FeatureType))
            {
                treatAsHard = true;
            }
            else if (_policy.BatchableIdentityTypes.Contains(fa.FeatureType))
            {
                treatAsHard = frequencyRatio < _policy.TemplateFrequencyRatio;
            }
            else
            {
                treatAsHard = true;
            }

            var baseWeight = BaseWeight(fa);
            double weight = treatAsHard
                ? baseWeight
                : frequencyExempt
                    ? baseWeight * RareErrorWeight(df, totalDocs)
                    : baseWeight * Idf(df, totalDocs);

            findings.Add(new MatchFinding
            {
                Channel = fa.Channel,
                FeatureType = fa.FeatureType,
                SharedKey = fa.Key,
                BidderARawValue = fa.RawValue,
                BidderBRawValue = fb.RawValue,
                SourcePartA = fa.SourcePart,
                SourcePartB = fb.SourcePart,
                IsHardIdentifier = treatAsHard,
                Weight = Math.Round(weight, 3),
                DocumentFrequency = df
            });
        }
    }

    private void MatchText(BidDocument a, BidDocument b,
        Dictionary<string, TextSignature> sig, List<MatchFinding> findings)
    {
        if (!sig.TryGetValue(a.BidderName, out var sa) ||
            !sig.TryGetValue(b.BidderName, out var sb) ||
            sa.Bigrams.Count < 50 || sb.Bigrams.Count < 50)
            return;

        var simHashSim = TextFingerprint.HammingSimilarity(sa.SimHash, sb.SimHash);
        var jaccard = TextFingerprint.Jaccard(
            sa.Bigrams.ToHashSet(), sb.Bigrams.ToHashSet());
        var minHashSim = TextFingerprint.MinHashSimilarity(sa.MinHash, sb.MinHash);
        var blended = 0.5 * simHashSim + 0.3 * jaccard + 0.2 * minHashSim;

        if (blended < _policy.TextSimilarityThreshold) return;

        // 折减：正文相似按区分度给权，模板化文本会因高频被压低
        var weight = _policy.ChannelWeights[EvidenceChannel.ContentFingerprint]
                     * blended * blended;
        findings.Add(new MatchFinding
        {
            Channel = EvidenceChannel.ContentFingerprint,
            FeatureType = "text.blendedSimilarity",
            SharedKey = "blended-sim",
            BidderARawValue = $"simHash={simHashSim:F3};jaccard={jaccard:F3};minHash={minHashSim:F3}",
            BidderBRawValue = $"blended={blended:F3}",
            SourcePartA = "body",
            SourcePartB = "body",
            IsHardIdentifier = false,
            Weight = Math.Round(weight, 3),
            DocumentFrequency = 0
        });
    }

    private void MatchQuotes(BidDocument a, BidDocument b, List<MatchFinding> findings)
    {
        if (a.QuoteLines.Count == 0 || b.QuoteLines.Count == 0) return;

        var cmp = QuoteComparer.Compare(a.QuoteLines, b.QuoteLines);
        if (cmp.SharedItemCount == 0) return;

        // 单价高度雷同：正常独立报价不可能在大量分项上完全相同
        if (cmp.PriceAgreementRatio >= _policy.QuotePriceAgreementRatio &&
            cmp.SharedItemCount >= 5)
        {
            findings.Add(new MatchFinding
            {
                Channel = EvidenceChannel.QuoteStructure,
                FeatureType = "quote.unitPriceAgreement",
                SharedKey = $"agree={cmp.SameUnitPriceCount}/{cmp.SharedItemCount}",
                BidderARawValue = $"{cmp.SameUnitPriceCount}/{cmp.SharedItemCount} 项单价完全相同",
                BidderBRawValue = $"雷同率 {cmp.PriceAgreementRatio:P1}",
                SourcePartA = "xl/worksheets",
                SourcePartB = "xl/worksheets",
                IsHardIdentifier = false,
                Weight = Math.Round(
                    _policy.ChannelWeights[EvidenceChannel.QuoteStructure] *
                    cmp.PriceAgreementRatio, 3),
                DocumentFrequency = 0
            });
        }

        // 共同漏项：两家在同一批清单项上同时缺报
        if (cmp.SharedMissingCodes.Count >= 3)
        {
            var sample = string.Join(",", cmp.SharedMissingCodes.Take(5));
            findings.Add(new MatchFinding
            {
                Channel = EvidenceChannel.QuoteStructure,
                FeatureType = "quote.sharedMissing",
                SharedKey = Fingerprinting.TextFingerprint.Normalize(
                    string.Join("|", cmp.SharedMissingCodes.Take(20))),
                BidderARawValue = $"共同缺项 {cmp.SharedMissingCodes.Count} 个：{sample}",
                BidderBRawValue = sample,
                SourcePartA = "xl/worksheets",
                SourcePartB = "xl/worksheets",
                IsHardIdentifier = false,
                Weight = Math.Min(
                    _policy.ChannelWeights[EvidenceChannel.QuoteStructure],
                    1 + cmp.SharedMissingCodes.Count * 0.5),
                DocumentFrequency = 0
            });
        }
    }

    private RiskLevel DecideLevel(List<MatchFinding> findings, double total)
    {
        var hasHard = findings.Any(f => f.IsHardIdentifier);
        var channels = findings.Select(f => f.Channel).Distinct().Count();

        if (hasHard) return RiskLevel.High;
        if (total >= _policy.HighScoreWithoutHardThreshold &&
            channels >= _policy.MinIndependentChannelsForMedium)
            return RiskLevel.High;
        if (total >= _policy.MediumScoreThreshold &&
            channels >= _policy.MinIndependentChannelsForMedium)
            return RiskLevel.Medium;
        if (findings.Count > 0) return RiskLevel.Low;
        return RiskLevel.None;
    }

    private double BaseWeight(ExtractedFeature f)
    {
        if (_policy.FeatureWeights.TryGetValue(f.FeatureType, out var w)) return w;
        if (_policy.FeatureWeights.TryGetValue("custom.*", out var cw) &&
            f.FeatureType.StartsWith("custom.", StringComparison.Ordinal))
            return cw;
        return _policy.ChannelWeights[f.Channel];
    }

    /// <summary>
    /// IDF = ln(N / df) + 1 的归一化形式。df 越小（越稀有）权重越高，
    /// df 接近 N（模板共性）时趋近于 1/N，贡献被压到很低。
    /// </summary>
    private static double Idf(int df, int n)
    {
        var ratio = (double)n / Math.Max(1, df);
        return Math.Log(ratio + 1) / Math.Log(n + 1) + 0.15;
    }

    /// <summary>
    /// 同源错漏的稀有度权重。核心是"共有该错误的绝对家数"而非单纯占比：
    /// 两三家共有的错误极可疑（权重接近 1）；随共有家数增多而衰减，
    /// 达到模板家数门槛且全员一致时趋近于 0（已在上方直接丢弃，这里仅兜底）。
    /// </summary>
    private double RareErrorWeight(int df, int total)
    {
        if (df < _policy.MinBiddersForTemplateError)
        {
            // 小批次：共有家数越少越可疑，2 家给满权，3 家略降
            return df <= 2 ? 1.0 : 0.8;
        }
        return Math.Pow(Math.Max(0, 1 - (double)df / total), 2);
    }

    private sealed record TextSignature(
        ulong SimHash,
        IReadOnlyList<string> Bigrams,
        ulong[] MinHash);
}
