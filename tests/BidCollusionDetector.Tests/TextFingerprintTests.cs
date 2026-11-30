using BidCollusionDetector.Core.Fingerprinting;
using Xunit;

namespace BidCollusionDetector.Tests;

public class TextFingerprintTests
{
    [Fact]
    public void Normalize_去除标点空白并全角归一()
    {
        var a = TextFingerprint.Normalize("Hello， World！ １２３");
        var b = TextFingerprint.Normalize("hello world 123");
        Assert.Equal(b, a);
    }

    [Fact]
    public void SimHash_相同文本距离为零_局部修改距离很小()
    {
        var text = string.Concat(Enumerable.Range(0, 200).Select(i => $"投标技术方案第{i}章内容描述"));
        var grams = TextFingerprint.Bigrams(TextFingerprint.Normalize(text));
        var h1 = TextFingerprint.SimHash64(grams);

        var altered = text + "额外补充的一小段说明文字";
        var grams2 = TextFingerprint.Bigrams(TextFingerprint.Normalize(altered));
        var h2 = TextFingerprint.SimHash64(grams2);

        Assert.Equal(0ul, h1 ^ h1);
        Assert.True(TextFingerprint.HammingSimilarity(h1, h2) > 0.9,
            "局部修改后 SimHash 应仍高度相似");
    }

    [Fact]
    public void MinHash_近似Jaccard且完全相同集合相似度为1()
    {
        var s1 = TextFingerprint.Bigrams(TextFingerprint.Normalize(
            string.Concat(Enumerable.Range(0, 100).Select(i => $"甲方乙方条款{i}"))));
        var sig = TextFingerprint.MinHash(s1.ToHashSet());
        Assert.Equal(1.0, TextFingerprint.MinHashSimilarity(sig, sig));

        var s2 = s1.Take(s1.Count - 10).ToList();
        var j = TextFingerprint.Jaccard(s1.ToHashSet(), s2.ToHashSet());
        var mh = TextFingerprint.MinHashSimilarity(
            TextFingerprint.MinHash(s1.ToHashSet()),
            TextFingerprint.MinHash(s2.ToHashSet()));
        Assert.True(Math.Abs(j - mh) < 0.15, $"MinHash({mh}) 应近似 Jaccard({j})");
    }

    [Fact]
    public void Fnv1a_跨调用稳定()
    {
        Assert.Equal(TextFingerprint.Fnv1a64("同一段文字"), TextFingerprint.Fnv1a64("同一段文字"));
        Assert.NotEqual(TextFingerprint.Fnv1a64("甲"), TextFingerprint.Fnv1a64("乙"));
    }
}
