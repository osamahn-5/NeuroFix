using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>جامع أدلة فرعي واحد. كل جامع في ملف خاص ومصادره قابلة للتبديل في الاختبار.</summary>
public interface IEvidenceCollector
{
    Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct);
}

internal static class EvidenceFactory
{
    public static Evidence Create(
        string id,
        string kind,
        string summary,
        TimeProvider time,
        params (string Key, string Value)[] data)
    {
        var map = new Dictionary<string, string>(data.Length, StringComparer.Ordinal);
        foreach (var (key, value) in data)
        {
            map[key] = value;
        }

        return new Evidence(id, SectionId.Performance, kind, summary, map, time.GetUtcNow());
    }
}
