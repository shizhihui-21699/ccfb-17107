# 开标后标书串标自动识别模块

面向公共资源交易电子招投标平台的开标后比对模块。从标书**文档内部**提取作者/修订信息、
编制工具机器特征、报价分项结构与同源错漏，自动发现陪标团伙的关联线索。

> 定位：本模块产出的是**疑点线索和电子数据证据**，不构成串通投标的最终认定。
> 认定权在行政监督部门 / 纪检监察机关。所有结论均可回溯到文档内部具体部件与原始值。

## 一、判据怎么定（核心设计）

串标识别的最大难点是：**同一招标文件模板、同一款造价软件，本来就让标书高度相似**；
而且串标方会清掉文档属性再导出。判据据此分三层、区别对待。

### A 类：机器 / 作者硬标识（命中即高风险）

这些标识正常独立投标人不可能相同，复制文件或同一台机器编制才会一致：

| 特征 | 来源部件 | 为何清属性也残留 |
|---|---|---|
| `word.docId` 文档唯一 ID | `document.xml` / `settings.xml` | 在正文与设置里各存一份，清 core 属性不影响 |
| `word.rsid` 会话 ID | 同上 | 复制即携带，标识同一编辑会话 |
| `core.identifier` / 自定义 GUID | `core.xml` / `custom.xml` | WPS/造价工具的内部签名、授权标识 |
| `app.template` / `attachedTemplate` | `app.xml` / `settings.xml` | 含本机用户路径 `C:\Users\张三\...` |
| `rels.externalTarget` | `*.rels` | 外部链接残留编制者目录结构 |
| `pdf.id.persistent` | PDF trailer `/ID` | 持久 ID，再导出常保持不变 |
| 修订 / 批注 / people 作者 | `document.xml`、`comments.xml`、`people.xml` | **正文里的人工痕迹，清文档属性清不掉** |

硬标识再分三小类，避免误伤：

1. **唯一性 ID/路径**（docId、rsid、GUID、模板路径、PDF /ID）：任何情况都按硬标识；
2. **可批量默认的文档属性**（creator、company、manager）：造价软件可能批量写同一个默认值，
   仅当**少数几家**相同时才算硬证据；若全员一致则降级为普通内容特征并做 IDF 折减；
3. **正文人工痕迹**（修订/批注作者）：模板无法批量预置，始终按硬标识。

### B 类：内容 / 报价雷同（多通道独立印证，IDF 折减压制模板共性）

- **正文指纹**：规范化后取字符 bigram，计算 SimHash（海明距离）+ MinHash + Jaccard 融合相似度。
- **报价结构**：以清单编码为对齐主键，比较单价雷同率（分母只算双方都报价的可比项）、共同漏项。
- **同源错漏**：相同错误单元格（`#DIV/0!` 等）、同构公式（比对键剥除单元格坐标，只留公式结构）。

**模板共性的处理（关键）**：

- 普通内容特征按文档频率做 IDF 折减——出现在 ≥80% 标书中的特征视为模板共性，直接丢弃；
- 同源错漏用**稀有性赋权**：
  - 两三家共有的错误极可疑（给满权重）；
  - 只有当**足够多家数（默认 ≥4）且全员一致**时，才判定为软件模板自带缺陷而丢弃；
  - 这样既抓住"少数几家犯同一个错"的串标铁证，又不被模板自带错误误伤。

### C 类：弱信号（时间戳、字体、嵌入对象等）

时间戳按**小时分桶**（精确到分钟的相同多属巧合），权重低，只作辅助。

### 定级规则

- 命中任一 A 类硬标识 → **高风险**；
- 无硬标识但 B 类多独立通道累计 ≥25 分且覆盖 ≥2 通道 → **高风险**；
- 累计 ≥12 分且覆盖 ≥2 通道 → **中风险**；
- 有零星弱信号 → **低风险**；
- 强关联对用并查集聚类成**涉嫌团伙**（连通分量）。

权重与阈值全部集中在 `DetectionPolicy`，可用平台历史数据回测后调参。

## 二、项目结构

```
src/BidCollusionDetector.Core
├── Enums.cs                     证据通道、风险等级、文档格式枚举
├── Models.cs / Findings.cs      标书、特征、配对结论、报告的数据模型
├── Fingerprinting/TextFingerprint.cs   SimHash / MinHash / Jaccard / FNV-1a
├── Parsing
│   ├── FileFormatDetector.cs    按 magic bytes 识别 docx/xlsx/pdf/ole（不信扩展名）
│   ├── Hashing.cs               文件与部件 SHA-256 固化
│   ├── DocPropsExtractor.cs     core/app/custom 属性、关系文件路径
│   ├── WordExtractor.cs         rsid、docId、修订/批注作者、正文
│   ├── ExcelExtractor.cs        报价分项、公式、错误单元格、隐藏表
│   ├── PdfExtractor.cs          PDF /ID、文档信息、XMP DocumentID
│   ├── DocumentParser.cs        单文件解析入口（含 OLE 兜底字符串扫描）
│   └── BidderDocumentMerger.cs  同一投标人多文件合并为一个逻辑主体
├── Analysis
│   ├── DetectionPolicy.cs       权重、阈值、硬标识分类（判据集中地）
│   ├── CollusionAnalyzer.cs     频率统计、IDF、两两比对、定级、聚类
│   ├── QuoteComparer.cs         报价结构比对
│   └── DisjointSet.cs           团伙并查集
└── Reporting/ReportWriter.cs    无 BOM JSON + 可读 HTML 报告
src/BidCollusionDetector.Cli     命令行入口
tests/BidCollusionDetector.Tests 内存构造真实 OOXML/PDF 的端到端测试
```

## 三、使用

```bash
# 标书目录：每个投标人一个子文件夹，其下放该投标人的全部标书文件
dotnet run --project src/BidCollusionDetector.Cli -- \
  analyze <项目编号> <标书目录> --out <报告目录>
```

输出 `<项目>-report.json`（系统对接/留痕）与 `<项目>-report.html`（稽查阅读）。

## 四、证据链与可复核性

- 每个文件、每个 OOXML 内部部件都计算 SHA-256，防篡改、可举证；
- 每条 `MatchFinding` 保留双方原始值与来源部件（如 `word/settings.xml`），可定位到文档内部位置；
- 全部哈希为确定性算法（FNV-1a、固定种子 MinHash），结果跨进程可复现；
- 报告显著标注"线索而非认定"的合规边界。

## 五、局限与生产化建议

- OLE 旧版 `.doc/.xls/.wps/.et` 当前为字节串扫描兜底，建议接入 OpenMcdf 做结构化解析；
- PDF 正文提取为轻量实现，扫描件/压缩流需接 OCR 与专用 PDF 库；
- 文本指纹未做中文分词，采用字符 bigram；如需更强语义判别可接入分词与向量模型；
- 阈值应基于本平台历史项目（含已查实串标案例）回测校准，而非直接采用默认值；
- 建议结合 MAC 地址、上传 IP、证书序列号、保函编号等平台侧数据交叉印证。
