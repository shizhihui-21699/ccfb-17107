namespace BidCollusionDetector.Core.Analysis;

/// <summary>并查集：把强关联的投标人对合并成涉嫌团伙（连通分量）。</summary>
internal sealed class DisjointSet
{
    private readonly Dictionary<string, string> _parent = new();

    public void Add(string x)
    {
        if (!_parent.ContainsKey(x)) _parent[x] = x;
    }

    public string Find(string x)
    {
        Add(x);
        var root = x;
        while (_parent[root] != root) root = _parent[root];
        // 路径压缩
        while (_parent[x] != root)
        {
            var next = _parent[x];
            _parent[x] = root;
            x = next;
        }
        return root;
    }

    public void Union(string a, string b)
    {
        var ra = Find(a);
        var rb = Find(b);
        if (ra != rb) _parent[ra] = rb;
    }

    public List<List<string>> Components()
    {
        var groups = new Dictionary<string, List<string>>();
        foreach (var node in _parent.Keys.ToList())
        {
            var root = Find(node);
            if (!groups.TryGetValue(root, out var list))
            {
                list = new List<string>();
                groups[root] = list;
            }
            list.Add(node);
        }
        return groups.Values
            .Where(g => g.Count > 1)
            .Select(g => { g.Sort(StringComparer.Ordinal); return g; })
            .OrderBy(g => g[0], StringComparer.Ordinal)
            .ToList();
    }
}
