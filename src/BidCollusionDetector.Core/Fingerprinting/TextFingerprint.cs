using System.Globalization;
using System.Text;

namespace BidCollusionDetector.Core.Fingerprinting;

/// <summary>
/// 文本规范化与指纹。中文无分词库时，采用"规范化 + 字符二元组(bigram)"作为特征，
/// 对模板化、复制粘贴、局部改写都稳定；所有哈希使用确定性算法，保证可复现、可举证。
/// </summary>
public static class TextFingerprint
{
    /// <summary>NFKC 归一、去空白与标点、全角转半角、英文小写。</summary>
    public static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        text = text.Normalize(NormalizationForm.FormKC);
        var sb = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || Rune.IsPunctuation(rune) || Rune.IsControl(rune))
                continue;
            if (Rune.IsLetterOrDigit(rune))
                sb.Append(Rune.ToLower(rune, CultureInfo.InvariantCulture).ToString());
        }
        return sb.ToString();
    }

    /// <summary>字符 bigram 集合（去重），作为 MinHash/Jaccard 的 shingle。</summary>
    public static IReadOnlyList<string> Bigrams(string normalized)
    {
        if (normalized.Length < 2)
            return normalized.Length == 1 ? new[] { normalized } : Array.Empty<string>();
        var set = new HashSet<string>(normalized.Length);
        for (var i = 0; i < normalized.Length - 1; i++)
            set.Add(normalized.Substring(i, 2));
        return set.ToList();
    }

    /// <summary>稳定 64 位 FNV-1a 哈希（不依赖框架的字符串哈希，跨进程一致）。</summary>
    public static ulong Fnv1a64(string s)
    {
        const ulong fnvOffset = 14695981039346656037UL;
        const ulong fnvPrime = 1099511628211UL;
        var hash = fnvOffset;
        foreach (var b in Encoding.UTF8.GetBytes(s))
        {
            hash ^= b;
            hash *= fnvPrime;
        }
        return hash;
    }

    /// <summary>
    /// 64 位 SimHash。海明距离越小越相似；适合对长文做近重复检测，
    /// 可解释为"逐位投票"，对少量增删不敏感。
    /// </summary>
    public static ulong SimHash64(IEnumerable<string> features)
    {
        var bits = new int[64];
        foreach (var f in features)
        {
            var h = Fnv1a64(f);
            for (var i = 0; i < 64; i++)
                bits[i] += ((h >> i) & 1UL) == 1 ? 1 : -1;
        }
        ulong result = 0;
        for (var i = 0; i < 64; i++)
            if (bits[i] > 0) result |= 1UL << i;
        return result;
    }

    public static int HammingDistance(ulong a, ulong b)
    {
        var x = a ^ b;
        var count = 0;
        while (x != 0) { count++; x &= x - 1; }
        return count;
    }

    /// <summary>海明相似度，1.0 为完全相同，0.0 为完全不同。</summary>
    public static double HammingSimilarity(ulong a, ulong b) => 1.0 - HammingDistance(a, b) / 64.0;

    /// <summary>
    /// MinHash 签名，numPerms 个最小值；用固定参数的通用哈希模拟置换，
    /// 签名相等比例近似 Jaccard，便于大规模两两比对。
    /// </summary>
    public static ulong[] MinHash(IReadOnlyCollection<string> shingles, int numPerms = 128, int seed = 20260101)
    {
        const ulong prime = 18446744073709551557UL; // 小于 2^64 的最大素数
        var rng = new DeterministicRng(seed);
        var coeffs = new (ulong a, ulong b)[numPerms];
        for (var i = 0; i < numPerms; i++)
            coeffs[i] = (rng.NextNonZero(prime), rng.NextNonZero(prime));

        var sig = new ulong[numPerms];
        Array.Fill(sig, ulong.MaxValue);
        foreach (var s in shingles)
        {
            var h = Fnv1a64(s);
            for (var i = 0; i < numPerms; i++)
            {
                var (a, b) = coeffs[i];
                var v = (a * h + b) % prime;
                if (v < sig[i]) sig[i] = v;
            }
        }
        return sig;
    }

    public static double MinHashSimilarity(ulong[] x, ulong[] y)
    {
        if (x.Length != y.Length) throw new ArgumentException("签名长度不一致");
        if (x.Length == 0) return 0;
        var eq = 0;
        for (var i = 0; i < x.Length; i++) if (x[i] == y[i]) eq++;
        return eq / (double)x.Length;
    }

    public static double Jaccard(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b)
    {
        if (a.Count == 0 && b.Count == 0) return 0;
        var inter = 0;
        // 以较小集合遍历求交集
        var (small, large) = a.Count <= b.Count ? (a, b) : (b, a);
        var largeSet = large as HashSet<string> ?? new HashSet<string>(large);
        foreach (var s in small) if (largeSet.Contains(s)) inter++;
        var union = a.Count + b.Count - inter;
        return union == 0 ? 0 : inter / (double)union;
    }
}

/// <summary>确定性 LCG，仅用于 MinHash 系数，避免随机数导致结果不可复现。</summary>
internal sealed class DeterministicRng
{
    private ulong _state;
    public DeterministicRng(int seed) => _state = (ulong)seed;

    public ulong NextNonZero(ulong max)
    {
        // Knuth MMIX LCG 参数
        _state = _state * 6364136223846793005UL + 1442695040888963407UL;
        var v = _state % max;
        return v == 0 ? 1 : v;
    }
}
