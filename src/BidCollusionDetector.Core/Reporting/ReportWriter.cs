using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BidCollusionDetector.Core.Reporting;

/// <summary>
/// 报告序列化。JSON 供平台系统对接与留痕，HTML 供稽查人员阅读。
/// 枚举输出为中文名，便于非技术人员理解。
/// </summary>
public static class ReportWriter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string ToJson(AnalysisReport report) =>
        JsonSerializer.Serialize(report, JsonOpts);

    public static void WriteJson(AnalysisReport report, string path) =>
        // 使用无 BOM 的 UTF-8：带 BOM 会导致部分 JSON 解析器（含 Python json）报错
        File.WriteAllText(path, ToJson(report), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    public static string ToHtml(AnalysisReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
<!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>串标识别分析报告</title>
<style>
:root{--bg:#f6f7f9;--card:#fff;--ink:#1f2733;--muted:#66707d;--line:#e3e7ec;
--high:#c0392b;--mid:#d68910;--low:#2471a3;--ok:#1e8449}
@media(prefers-color-scheme:dark){:root{--bg:#15181d;--card:#1e232b;--ink:#e7ebf0;
--muted:#9aa4b0;--line:#313842;--high:#ff6b5e;--mid:#ffb74d;--low:#5dade2;--ok:#58d68d}}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.6 -apple-system,"PingFang SC","Microsoft YaHei",sans-serif;padding:24px}
.wrap{max-width:1080px;margin:0 auto}
h1{font-size:22px;margin:0 0 4px}.sub{color:var(--muted);font-size:13px;margin-bottom:20px}
.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:18px;margin-bottom:16px}
table{width:100%;border-collapse:collapse;font-size:13px}
th,td{text-align:left;padding:8px 10px;border-bottom:1px solid var(--line);vertical-align:top}
th{color:var(--muted);font-weight:600;white-space:nowrap}
.tag{display:inline-block;padding:2px 9px;border-radius:999px;font-size:12px;font-weight:600;color:#fff}
.t-High{background:var(--high)}.t-Medium{background:var(--mid)}.t-Low{background:var(--low)}.t-None{background:var(--ok)}
.score{font-weight:700}.mono{font-family:ui-monospace,Menlo,Consolas,monospace;font-size:12px;color:var(--muted)}
details{margin-top:6px}summary{cursor:pointer;font-weight:600}
.finding{border-left:3px solid var(--line);padding:8px 12px;margin:8px 0;background:var(--bg);border-radius:0 6px 6px 0}
.finding.hard{border-left-color:var(--high)}
.cluster{display:inline-block;background:var(--bg);border:1px solid var(--line);border-radius:8px;padding:8px 12px;margin:4px 8px 4px 0}
code{background:var(--bg);padding:1px 5px;border-radius:4px}
</style></head><body><div class="wrap">
""");

        sb.AppendLine($"<h1>串标识别分析报告</h1>");
        sb.AppendLine($"<div class=\"sub\">项目编号：{Esc(report.ProjectId)}　|　" +
                      $"分析时间(UTC)：{report.AnalyzedAt:yyyy-MM-dd HH:mm}　|　投标人数：{report.BidderCount}</div>");

        // 团伙聚类
        sb.AppendLine("<div class=\"card\"><h2 style=\"margin-top:0;font-size:17px\">涉嫌关联团伙</h2>");
        if (report.SuspectClusters.Count == 0)
            sb.AppendLine("<p style=\"color:var(--muted)\">未发现需聚类的强关联投标人。</p>");
        foreach (var cluster in report.SuspectClusters)
            sb.AppendLine("<span class=\"cluster\">" +
                          string.Join(" ⇄ ", cluster.Select(Esc)) + "</span>");
        sb.AppendLine("</div>");

        // 两两比对
        sb.AppendLine("<div class=\"card\"><h2 style=\"margin-top:0;font-size:17px\">两两比对明细</h2>");
        sb.AppendLine("<table><thead><tr><th>投标人 A</th><th>投标人 B</th><th>风险等级</th>" +
                      "<th>评分</th><th>硬标识命中</th><th>证据通道</th><th></th></tr></thead><tbody>");
        foreach (var p in report.Pairs)
        {
            sb.AppendLine("<tr>" +
                          $"<td>{Esc(p.BidderA)}</td>" +
                          $"<td>{Esc(p.BidderB)}</td>" +
                          $"<td><span class=\"tag t-{p.RiskLevel}\">{LevelText(p.RiskLevel)}</span></td>" +
                          $"<td class=\"score\">{p.TotalScore}</td>" +
                          $"<td>{(p.HardHits.Count == 0 ? "—" : string.Join("、", p.HardHits.Select(Esc)))}</td>" +
                          $"<td class=\"mono\">{string.Join("、", p.HitChannels.Select(c => c.ToString()))}</td>" +
                          "<td><details><summary>证据</summary>" +
                          RenderFindings(p.Findings) + "</details></td></tr>");
        }
        sb.AppendLine("</tbody></table></div>");

        sb.AppendLine("""
<p class="sub">说明：本报告为开标后的<b>疑点线索</b>，依据文档内部残留的作者/机器标识、编制工具特征、报价结构与同源错漏自动生成，
不构成串通投标的最终认定。所有特征均保留原始值与来源部件，文件及内部部件已做 SHA-256 固化，供行政监督/纪检监察部门复核与电子数据取证。</p>
</div></body></html>
""");
        return sb.ToString();
    }

    private static string RenderFindings(IReadOnlyList<MatchFinding> findings)
    {
        var sb = new StringBuilder();
        foreach (var f in findings.OrderByDescending(x => x.Weight))
        {
            sb.AppendLine($"<div class=\"finding{(f.IsHardIdentifier ? " hard" : "")}\">");
            sb.AppendLine($"<b>{Esc(f.FeatureType)}</b>　权重 {f.Weight}　" +
                          (f.IsHardIdentifier ? "<span class=\"tag t-High\">硬标识</span>" : $"文档频率 {f.DocumentFrequency}"));
            sb.AppendLine($"<div class=\"mono\">来源：{Esc(f.SourcePartA)} / {Esc(f.SourcePartB)}</div>");
            sb.AppendLine($"<div>A：{Esc(Trunc(f.BidderARawValue))}</div>");
            sb.AppendLine($"<div>B：{Esc(Trunc(f.BidderBRawValue))}</div>");
            sb.AppendLine("</div>");
        }
        return sb.ToString();
    }

    private static string LevelText(RiskLevel l) => l switch
    {
        RiskLevel.High => "高风险",
        RiskLevel.Medium => "中风险",
        RiskLevel.Low => "低风险",
        _ => "无关联"
    };

    private static string Esc(string s) => System.Net.WebUtility.HtmlEncode(s ?? string.Empty);
    private static string Trunc(string s) => s.Length > 300 ? s[..300] + "…" : s;
}
