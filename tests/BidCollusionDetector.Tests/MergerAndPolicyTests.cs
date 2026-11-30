using BidCollusionDetector.Core;
using BidCollusionDetector.Core.Analysis;
using BidCollusionDetector.Core.Parsing;
using Xunit;

namespace BidCollusionDetector.Tests;

public class MergerAndPolicyTests
{
    private static readonly DocumentParser Parser = new();
    private static readonly CollusionAnalyzer Analyzer = new(DetectionPolicy.Default);

    private static BidDocument Parse(string bidder, byte[] bytes, string ext)
    {
        var dir = Directory.CreateTempSubdirectory("merge_");
        var path = Path.Combine(dir.FullName, bidder + ext);
        File.WriteAllBytes(path, bytes);
        return Parser.Parse(path, bidder);
    }

    [Fact]
    public void 同一投标人多文件_合并为一个逻辑主体_不产生重复配对()
    {
        var docx = Parse("甲", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
        {
            Creator = "作者甲", DocId = Guid.NewGuid().ToString()
        }), ".docx");
        var xlsx = Parse("甲", SampleFileBuilder.BuildXlsx(new SampleFileBuilder.XlsxOptions
        {
            Creator = "作者甲", Rows = new List<SampleFileBuilder.QuoteRow>
            {
                new("010101001001", "土方", "m3", 10m, 5m, 50m),
                new("010101002001", "回填", "m3", 8m, 4m, 32m)
            }
        }), ".xlsx");

        var merged = BidderDocumentMerger.Merge("甲", new[] { docx, xlsx });

        // 特征去重、报价行汇总、部件哈希按文件名前缀隔离
        Assert.Equal("甲", merged.BidderName);
        Assert.True(merged.QuoteLines.Count >= 2);
        Assert.Contains(merged.PartHashes.Keys, k => k.StartsWith("甲.docx!") || k.Contains("!word/"));
        Assert.Matches("^[0-9A-F]{64}$", merged.FileHash);

        // 两个投标人各含多文件时，配对数恰为 1，不出现同主体重复配对
        var other = BidderDocumentMerger.Merge("乙", new[]
        {
            Parse("乙", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
            {
                Creator = "作者乙", DocId = Guid.NewGuid().ToString()
            }), ".docx")
        });
        var report = Analyzer.Analyze("M-1", new[] { merged, other });
        Assert.Single(report.Pairs);
    }

    [Fact]
    public void 全员一致的错误_在大批次中按模板丢弃_不误判串标()
    {
        // 6 家投标人，各自独立，但报价表都带同一个 #DIV/0!（模拟造价软件模板自带缺陷）
        var docs = new List<BidDocument>();
        for (var i = 0; i < 6; i++)
        {
            var rows = Enumerable.Range(0, 6).Select(k =>
                new SampleFileBuilder.QuoteRow(
                    $"010101{k+1:000000}",
                    $"项{k}", "m3", 10m + i, 5m + i, 50m)).ToList();
            var doc = Parse($"单位{i}", SampleFileBuilder.BuildXlsx(new SampleFileBuilder.XlsxOptions
            {
                Creator = $"作者{i}",
                Company = $"公司{i}",
                DocId = Guid.NewGuid().ToString(),
                Rows = rows
            }), ".xlsx");
            docs.Add(doc);
        }

        var report = Analyzer.Analyze("M-2", docs);

        // 全员共有的错误单元格应被模板规则丢弃，不产生高风险
        Assert.DoesNotContain(report.Pairs, p => p.RiskLevel == RiskLevel.High);
        Assert.All(report.Pairs, p =>
            Assert.DoesNotContain(p.Findings, f => f.FeatureType == "sheet.errorCell"));
    }

    [Fact]
    public void 少数几家共有的错误_保留为同源错漏证据()
    {
        // 4 家中仅前 2 家带相同错误，另 2 家干净
        BidDocument Make(int i, bool withError) =>
            Parse($"单位{i}", SampleFileBuilder.BuildXlsx(new SampleFileBuilder.XlsxOptions
            {
                Creator = $"作者{i}", Company = $"公司{i}", DocId = Guid.NewGuid().ToString(),
                IncludeSharedError = withError,
                Rows = Enumerable.Range(0, 6).Select(k =>
                    new SampleFileBuilder.QuoteRow($"010101{k+1:000000}",
                        $"项{k}", "m3", 10m + i, 5m + i, 50m)).ToList()
            }), ".xlsx");

        var docs = new[] { Make(0, true), Make(1, true), Make(2, false), Make(3, false) };
        var report = Analyzer.Analyze("M-3", docs);
        var pair01 = report.Pairs.Single(p =>
            p.BidderA == "单位0" && p.BidderB == "单位1");

        Assert.Contains(pair01.Findings, f => f.FeatureType == "sheet.errorCell");
    }
}
