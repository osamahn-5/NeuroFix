using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Diagnosis;

/// <summary>عامل المقارنة في شرط التشخيص.</summary>
public enum Op
{
    Gt,
    Gte,
    Lt,
    Lte,
    Eq,
    Exists,
}

/// <summary>
/// شرط واحد: يبحث في أدلة من نوع <see cref="EvidenceKind"/> عن حقل <see cref="Field"/> ويقارنه بـ <see cref="Value"/>.
/// <see cref="Weight"/> بين 0 و 1.
/// </summary>
public sealed record Condition(string EvidenceKind, string Field, Op Op, string? Value, double Weight);

/// <summary>قاعدة تشخيص: تظهر كسبب إذا كانت الثقة ≥ <see cref="MinScore"/>.</summary>
public sealed record DiagnosisRule(
    string Id,
    SectionId Section,
    string TitleKey,
    Severity Impact,
    IReadOnlyList<Condition> Conditions,
    double MinScore,
    IReadOnlyList<string> SuggestedBrickIds);
