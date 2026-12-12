namespace NeuroFix.Core.Contracts;

/// <summary>
/// سبب مرجّح لمشكلة. <see cref="Confidence"/> بين 0 و 1.
/// <see cref="SuggestedBrickIds"/> تشير فقط إلى لبنات موجودة في مكتبة الإصلاحات.
/// </summary>
public sealed record Cause(
    string Id,
    string TitleKey,
    double Confidence,
    Severity Impact,
    IReadOnlyList<string> EvidenceIds,
    IReadOnlyList<string> SuggestedBrickIds);
