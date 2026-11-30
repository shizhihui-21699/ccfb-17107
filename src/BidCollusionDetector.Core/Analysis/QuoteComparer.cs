namespace BidCollusionDetector.Core.Analysis;

/// <summary>报价比对的一次结构性发现。</summary>
public sealed class QuoteComparison
{
    public int SharedItemCount { get; set; }
    public int OnlyInA { get; set; }
    public int OnlyInB { get; set; }
    public int SameUnitPriceCount { get; set; }
    public int SameTotalPriceCount { get; set; }
    public int SameQuantityCount { get; set; }

    /// <summary>两家共有且"编码相同但名称/单位异常一致或单价完全相同"的强一致项。</summary>
    public List<string> IdenticalPriceCodes { get; init; } = new();

    /// <summary>两家同时缺失的清单项（相对并集），用于发现一致的漏项。</summary>
    public List<string> SharedMissingCodes { get; init; } = new();

    /// <summary>双方都填报了单价的可比项数。</summary>
    public int ComparablePriceCount { get; set; }

    /// <summary>
    /// 单价雷同率：以"双方都有单价的可比项"为分母，排除错误单元格/未报价项，
    /// 避免个别缺项把整体雷同率拉低到阈值之下。
    /// </summary>
    public double PriceAgreementRatio =>
        ComparablePriceCount == 0 ? 0 : (double)SameUnitPriceCount / ComparablePriceCount;
}

/// <summary>
/// 以清单编码为对齐主键比较两份报价。模板会让清单"骨架"相同，
/// 因此真正有区分度的是：单价/合价的雷同程度、共同漏项、共同的异常值。
/// </summary>
public static class QuoteComparer
{
    public static QuoteComparison Compare(IReadOnlyList<QuoteLine> a, IReadOnlyList<QuoteLine> b)
    {
        var mapA = a.GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.First());
        var mapB = b.GroupBy(x => x.Code).ToDictionary(g => g.Key, g => g.First());

        var union = mapA.Keys.Union(mapB.Keys).ToHashSet();
        var shared = mapA.Keys.Intersect(mapB.Keys).ToHashSet();

        var result = new QuoteComparison
        {
            SharedItemCount = shared.Count,
            OnlyInA = mapA.Count - shared.Count,
            OnlyInB = mapB.Count - shared.Count,
            SharedMissingCodes = union.Except(shared).ToList()
        };

        foreach (var code in shared)
        {
            var x = mapA[code];
            var y = mapB[code];

            if (x.UnitPrice.HasValue && y.UnitPrice.HasValue)
            {
                result.ComparablePriceCount++;
                if (x.UnitPrice == y.UnitPrice)
                {
                    result.SameUnitPriceCount++;
                    result.IdenticalPriceCodes.Add(code);
                }
            }
            if (x.TotalPrice.HasValue && y.TotalPrice.HasValue && x.TotalPrice == y.TotalPrice)
                result.SameTotalPriceCount++;
            if (x.Quantity.HasValue && y.Quantity.HasValue && x.Quantity == y.Quantity)
                result.SameQuantityCount++;
        }

        return result;
    }
}
