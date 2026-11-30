namespace BidCollusionDetector.Core.Parsing;

/// <summary>抽取过程中的特征累加器，统一记录来源部件与硬标识标记。</summary>
internal sealed class FeatureAccumulator
{
    private readonly List<ExtractedFeature> _features = new();

    public void Add(EvidenceChannel channel, string featureType, string? key,
        string? rawValue, string sourcePart, bool hard)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(rawValue)) return;
        _features.Add(new ExtractedFeature
        {
            Channel = channel,
            FeatureType = featureType,
            Key = key!,
            RawValue = rawValue!,
            SourcePart = sourcePart,
            IsHardIdentifier = hard
        });
    }

    public List<ExtractedFeature> ToList() => _features;
}
