using BidCollusionDetector.Core;
using BidCollusionDetector.Core.Analysis;
using BidCollusionDetector.Core.Parsing;
using BidCollusionDetector.Core.Reporting;

// 用法：
//   BidCollusionDetector.Cli analyze <项目编号> <标书目录> [--out <报告目录>]
// 标书目录约定：每个投标人一个子文件夹（文件夹名=投标人名称），其下为该投标人的标书文件；
// 也支持直接在目录中放文件，此时以不含扩展名的文件名作为投标人名称。
if (args.Length < 3 || args[0] != "analyze")
{
    Console.Error.WriteLine("用法: BidCollusionDetector.Cli analyze <项目编号> <标书目录> [--out <报告目录>]");
    return 2;
}

var projectId = args[1];
var inputDir = args[2];
var outDir = args.Length >= 5 && args[3] == "--out" ? args[4] : Path.Combine(inputDir, "_reports");

if (!Directory.Exists(inputDir))
{
    Console.Error.WriteLine($"目录不存在: {inputDir}");
    return 2;
}

var supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
{
    ".docx", ".xlsx", ".pptx", ".doc", ".xls", ".wps", ".et", ".pdf"
};

var parser = new DocumentParser();
// 按投标人分组：key=投标人名称，value=该投标人的全部文件
var byBidder = new Dictionary<string, List<BidDocument>>(StringComparer.Ordinal);

void AddFile(string bidder, string file)
{
    Console.WriteLine($"解析: {bidder} <- {Path.GetFileName(file)}");
    var doc = parser.Parse(file, bidder);
    if (!byBidder.TryGetValue(bidder, out var list))
    {
        list = new List<BidDocument>();
        byBidder[bidder] = list;
    }
    list.Add(doc);
}

// 优先按"每个投标人一个子目录"组织
var subDirs = Directory.GetDirectories(inputDir);
foreach (var dir in subDirs)
{
    var bidder = Path.GetFileName(dir);
    foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                 .Where(f => supported.Contains(Path.GetExtension(f))))
        AddFile(bidder, file);
}

// 无子目录时，按文件名（去扩展名）作为投标人
if (byBidder.Count == 0)
{
    foreach (var file in Directory.EnumerateFiles(inputDir, "*", SearchOption.TopDirectoryOnly)
                 .Where(f => supported.Contains(Path.GetExtension(f))))
        AddFile(Path.GetFileNameWithoutExtension(file), file);
}

// 每个投标人的多份文件合并为一个逻辑投标文档，比对主体是投标人而非单个文件
var documents = byBidder
    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
    .Select(kv => BidderDocumentMerger.Merge(kv.Key, kv.Value))
    .ToList();

if (documents.Count < 2)
{
    Console.Error.WriteLine("有效标书不足 2 份，无法进行两两比对。");
    return 1;
}

Console.WriteLine($"共载入 {documents.Count} 份标书，开始两两比对…");
var report = new CollusionAnalyzer(DetectionPolicy.Default).Analyze(projectId, documents);

Directory.CreateDirectory(outDir);
var safeProject = string.Concat(projectId.Select(c =>
    Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
var jsonPath = Path.Combine(outDir, $"{safeProject}-report.json");
var htmlPath = Path.Combine(outDir, $"{safeProject}-report.html");
ReportWriter.WriteJson(report, jsonPath);
File.WriteAllText(htmlPath, ReportWriter.ToHtml(report));

// 控制台摘要
foreach (var p in report.Pairs.Where(p => p.RiskLevel != RiskLevel.None))
{
    var hard = p.HardHits.Count == 0 ? "无硬标识" : $"硬标识[{string.Join(",", p.HardHits)}]";
    Console.WriteLine($"  {Level(p.RiskLevel)} {p.BidderA} ~ {p.BidderB}  " +
                      $"评分={p.TotalScore} 通道={p.HitChannels.Count} {hard}");
}
foreach (var cluster in report.SuspectClusters)
    Console.WriteLine("  涉嫌团伙: " + string.Join(" ⇄ ", cluster));

Console.WriteLine();
Console.WriteLine($"JSON 报告: {jsonPath}");
Console.WriteLine($"HTML 报告: {htmlPath}");
return 0;

static string Level(RiskLevel l) => l switch
{
    RiskLevel.High => "[高风险]",
    RiskLevel.Medium => "[中风险]",
    RiskLevel.Low => "[低风险]",
    _ => "[无关联]"
};
