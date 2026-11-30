namespace BidCollusionDetector.Core;

/// <summary>
/// 证据通道。每一类对应《招标投标法实施条例》第四十条所列的一种串通情形，
/// 同时按"机器/作者硬标识(A类)"与"内容雷同(B/C类)"分层，便于分层赋权。
/// </summary>
public enum EvidenceChannel
{
    /// <summary>A类 文档元数据：作者、最后保存者、公司、应用程序、创建/修改时间、修订号。</summary>
    Metadata,

    /// <summary>A类 机器/编制工具硬标识：rsid、docId/GUID、模板路径、用户路径、PDF /ID、机器名。</summary>
    MachineFingerprint,

    /// <summary>A类 修订与批注：修订(w:ins/w:del)作者、批注作者、批注样式ID、共享修订日期。</summary>
    Revision,

    /// <summary>B类 正文文本指纹：SimHash/MinHash，区分模板相似与自编内容雷同。</summary>
    ContentFingerprint,

    /// <summary>B类 报价分项结构：清单编码对齐、缺项/增项、费率、单价雷同。</summary>
    QuoteStructure,

    /// <summary>B类 同源错漏：相同错别字、相同错误数值、相同公式、相同异常格式。</summary>
    SharedError,

    /// <summary>C类 宏/OLE/嵌入对象/字体等环境特征。</summary>
    EmbeddedObject,

    /// <summary>C类 时间戳行为：创建/修改/打印时间、编辑时长的异常聚集。</summary>
    Timing
}

/// <summary>线索风险等级。模块只产出线索，最终认定权在行政监督/纪检监察部门。</summary>
public enum RiskLevel
{
    /// <summary>未发现关联。</summary>
    None,

    /// <summary>仅C类弱信号或单一低权重内容信号，纳入观察。</summary>
    Low,

    /// <summary>多个相互独立的B类内容证据，建议人工复核。</summary>
    Medium,

    /// <summary>命中A类硬标识（同一作者/同一机器/同一编制授权/同一文档ID），应立案核查。</summary>
    High
}

/// <summary>标书文件格式，按文件签名而非扩展名判定。</summary>
public enum DocumentKind
{
    Unknown,
    Docx,   // OOXML：Word/WPS 文字
    Xlsx,   // OOXML：Excel/WPS 表格（报价表）
    Pptx,   // OOXML
    Doc,    // OLE 复合文档（旧版 Office/WPS）
    Xls,
    Pdf
}
