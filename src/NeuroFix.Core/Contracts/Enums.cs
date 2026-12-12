namespace NeuroFix.Core.Contracts;

/// <summary>مستوى خطورة الإصلاح: آمن / متوسط / حساس.</summary>
public enum FixLevel
{
    Safe = 0,
    Medium = 1,
    Sensitive = 2,
}

/// <summary>شدة تأثير السبب على الجهاز.</summary>
public enum Severity
{
    Info,
    Low,
    Medium,
    High,
    Critical,
}

/// <summary>أقسام التطبيق الستة.</summary>
public enum SectionId
{
    Performance,
    Gaming,
    Network,
    Hardware,
    Apps,
    Updates,
}

/// <summary>عمق الفحص: خفيف أو عميق.</summary>
public enum ScanDepth
{
    Light,
    Deep,
}

/// <summary>نوع معامل لبنة الإصلاح.</summary>
public enum ParamType
{
    String,
    Int,
    Bool,
    Enum,
}
