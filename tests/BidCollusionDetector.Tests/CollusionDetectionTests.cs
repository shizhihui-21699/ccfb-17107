using BidCollusionDetector.Core;
using BidCollusionDetector.Core.Analysis;
using BidCollusionDetector.Core.Parsing;
using Xunit;

namespace BidCollusionDetector.Tests;

public class CollusionDetectionTests
{
    private static readonly DocumentParser Parser = new();
    private static readonly CollusionAnalyzer Analyzer = new(DetectionPolicy.Default);

    private static BidDocument DocFromBytes(string bidder, byte[] bytes, string ext)
    {
        var dir = Directory.CreateTempSubdirectory("bidtest_");
        var path = Path.Combine(dir.FullName, bidder + ext);
        File.WriteAllBytes(path, bytes);
        return Parser.Parse(path, bidder);
    }

    private static string LongBody(string seed) =>
        string.Concat(Enumerable.Range(0, 120).Select(i => $"{seed}技术方案施工组织设计章节{i}内容"));

    [Fact]
    public void 同一作者与同一docId_即使清理核心属性_仍判高风险()
    {
        // 串标方A：保留作者；串标方B：清掉 core.xml，但 docId/rsid/修订作者仍残留
        var a = DocFromBytes("甲公司", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
        {
            Creator = "张三",
            Company = "某咨询工作室",
            DocId = "11223344-5566-7788-99AA-BBCCDDEEFF00",
            Rsid = "00AB12CD",
            RevisionAuthor = "张三",
            Body = LongBody("甲")
        }), ".docx");

        var b = DocFromBytes("乙公司", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
        {
            CleanCoreProps = true, // 模拟"清掉文档属性再导出"
            DocId = "11223344-5566-7788-99AA-BBCCDDEEFF00",
            Rsid = "00AB12CD",
            RevisionAuthor = "张三",
            Body = LongBody("乙")
        }), ".docx");

        var report = Analyzer.Analyze("TEST-001", new[] { a, b });
        var pair = report.Pairs.Single();

        Assert.Equal(RiskLevel.High, pair.RiskLevel);
        Assert.Contains(pair.HardHits, h => h == "word.docId");
        Assert.Contains(pair.HardHits, h => h == "word.rsid");
        Assert.Contains(pair.HardHits, h => h == "revision.author");
        // 乙的 core.xml 确实不存在，证明结论来自清洗后残留，而非被清掉的属性
        Assert.DoesNotContain(pair.Findings, f => f.FeatureType == "core.creator");
    }

    [Fact]
    public void 独立投标人_仅共享招标模板共性_不产生高风险()
    {
        // 五家投标人：模板正文高度相似（同一招标文件模板），但作者、docId、机器标识各不相同
        var docs = new List<BidDocument>();
        for (var i = 0; i < 5; i++)
        {
            docs.Add(DocFromBytes($"投标{i}号", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
            {
                Creator = $"独立作者{i}",
                Company = $"独立公司{i}",
                DocId = Guid.NewGuid().ToString(),
                Rsid = $"RSID{i:X6}",
                // 80% 以上篇幅相同，模拟同一招标模板/同一造价软件的天然相似
                Body = "统一招标文件通用条款" + LongBody("公共模板") + $"差异化响应{i}"
            }), ".docx"));
        }

        var report = Analyzer.Analyze("TEST-002", docs);
        Assert.DoesNotContain(report.Pairs, p => p.RiskLevel == RiskLevel.High);
        Assert.Empty(report.SuspectClusters);
    }

    [Fact]
    public void 报价表相同错误单元格与同公式_构成同源错漏证据()
    {
        var rowsA = new List<SampleFileBuilder.QuoteRow>
        {
            new("010101001001", "挖一般土方", "m3", 100m, 25.5m, 2550m),
            new("010101002001", "回填方", "m3", 80m, 18m, 1440m),
            new("010201001001", "混凝土垫层", "m3", 30m, 420m, 12600m),
            new("010301001001", "砖墙", "m3", 45m, 560m, 25200m),
            new("010401001001", "钢筋", "t", 6.2m, 4800m, 29760m),
            new("010501001001", "模板", "m2", 900m, 55m, 49500m)
        };
        // B 与 A 单价完全相同，并在同一单元格 B2 出现同样的 #DIV/0! 错误
        var rowsB = rowsA.Select(r => r).ToList();

        var a = DocFromBytes("报价甲", SampleFileBuilder.BuildXlsx(new SampleFileBuilder.XlsxOptions
        {
            Creator = "造价员A", Company = "造价咨询A", DocId = Guid.NewGuid().ToString(),
            Rows = rowsA
        }), ".xlsx");
        var b = DocFromBytes("报价乙", SampleFileBuilder.BuildXlsx(new SampleFileBuilder.XlsxOptions
        {
            Creator = "造价员B", Company = "造价咨询B", DocId = Guid.NewGuid().ToString(),
            Rows = rowsB
        }), ".xlsx");

        var report = Analyzer.Analyze("TEST-003", new[] { a, b });
        var pair = report.Pairs.Single();

        Assert.Contains(pair.Findings, f => f.FeatureType == "sheet.errorCell");
        Assert.Contains(pair.Findings, f => f.FeatureType == "quote.unitPriceAgreement");

        // 两个相互独立的 B 类通道（同源错漏 + 报价雷同）即应触及中风险门槛
        var channelScore = pair.Findings
            .Where(f => f.FeatureType is "sheet.errorCell" or "quote.unitPriceAgreement")
            .Sum(f => f.Weight);
        Assert.True(channelScore >= DetectionPolicy.Default.MediumScoreThreshold,
            $"同源错漏+报价雷同累计 {channelScore} 应达中风险阈值");
        Assert.Equal(RiskLevel.Medium, pair.RiskLevel);
    }

    [Fact]
    public void 相同PDF持久ID_判为机器指纹硬标识()
    {
        var a = DocFromBytes("PDF甲",
            SampleFileBuilder.BuildPdf("AABB00112233445566778899AABBCCDD", "李四", "WPS PDF"), ".pdf");
        var b = DocFromBytes("PDF乙",
            SampleFileBuilder.BuildPdf("AABB00112233445566778899AABBCCDD", "王五", "WPS PDF"), ".pdf");

        var report = Analyzer.Analyze("TEST-004", new[] { a, b });
        var pair = report.Pairs.Single();
        Assert.Equal(RiskLevel.High, pair.RiskLevel);
        Assert.Contains(pair.HardHits, h => h == "pdf.id.persistent");
    }

    [Fact]
    public void 三家两两强关联_聚类为同一涉嫌团伙()
    {
        var sharedDocId = "CAFEBABE-1234-5678-9ABC-DEF000000001";
        BidDocument Make(string bidder, string author) =>
            DocFromBytes(bidder, SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
            {
                Creator = author,
                DocId = sharedDocId, // 三份标书携带同一文档ID
                Body = LongBody(bidder)
            }), ".docx");

        var docs = new[] { Make("团伙甲", "赵"), Make("团伙乙", "钱"), Make("团伙丙", "孙") };
        var report = Analyzer.Analyze("TEST-005", docs);

        Assert.Single(report.SuspectClusters);
        Assert.Equal(3, report.SuspectClusters[0].Count);
        Assert.All(report.Pairs, p => Assert.Equal(RiskLevel.High, p.RiskLevel));
    }

    [Fact]
    public void IDF折减_全员相同的模板特征权重被压低()
    {
        // 四家都有相同公司名（模拟造价软件默认公司未改），不应被当作串标硬关联的主导证据
        var docs = new List<BidDocument>();
        for (var i = 0; i < 4; i++)
        {
            docs.Add(DocFromBytes($"单位{i}", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
            {
                Creator = $"作者{i}",
                Company = "软件默认公司名", // 全员相同
                DocId = Guid.NewGuid().ToString(),
                Rsid = $"R{i:X5}",
                Body = LongBody($"单位{i}")
            }), ".docx"));
        }
        var report = Analyzer.Analyze("TEST-006", docs);
        // company 是硬标识类型，按判据仍记录，但模板共性的内容特征（sheetName 等）不应推高到高风险
        Assert.DoesNotContain(report.Pairs, p => p.RiskLevel == RiskLevel.High);
    }

    [Fact]
    public void 证据链_文件哈希与来源部件均被固化()
    {
        var doc = DocFromBytes("哈希甲", SampleFileBuilder.BuildDocx(new SampleFileBuilder.DocxOptions
        {
            Creator = "周", DocId = Guid.NewGuid().ToString()
        }), ".docx");

        Assert.Matches("^[0-9A-F]{64}$", doc.FileHash);
        Assert.Contains(doc.PartHashes.Keys, k => k == "word/document.xml");
        Assert.All(doc.PartHashes.Values, h => Assert.Matches("^[0-9A-F]{64}$", h));
        Assert.All(doc.Features, f => Assert.False(string.IsNullOrWhiteSpace(f.SourcePart)));
    }
}
