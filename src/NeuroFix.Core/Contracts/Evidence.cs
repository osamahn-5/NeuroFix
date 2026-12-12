namespace NeuroFix.Core.Contracts;

/// <summary>
/// دليل ينتجه فاحص. تنبيه أمني: محتواه (أسماء عمليات، نصوص سجلات...) بيانات غير موثوقة دائماً،
/// لا يُنفَّذ ولا يُعامل كتعليمات أبداً.
/// </summary>
public sealed record Evidence(
    string Id,
    SectionId Section,
    string Kind,
    string Summary,
    IReadOnlyDictionary<string, string> Data,
    DateTimeOffset ObservedAt);
