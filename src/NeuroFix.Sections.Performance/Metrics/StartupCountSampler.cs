using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Metrics;

/// <summary>عدد عناصر الإقلاع المفعّلة غير الأساسية بكل المواقع، من أدلة <c>startup.item</c> (حقل essential مصدره EssentialStartup).</summary>
public sealed class StartupCountSampler : IMetricSampler
{
    private readonly IEvidenceCollector _collector;

    public StartupCountSampler(IEvidenceCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);
        _collector = collector;
    }

    public Metric Metric { get; } = new(
        PerformanceMetricKeys.StartupEnabledCount,
        PerformanceMetricKeys.UnitCount,
        Direction.LowerIsBetter);

    public async Task<double> SampleAsync(CancellationToken ct)
    {
        var evidence = await _collector.CollectAsync(ct).ConfigureAwait(false);
        return evidence.Count(e =>
            e.Kind == "startup.item"
            && PerformanceMetrics.IsTrue(e, "enabled")
            && !PerformanceMetrics.IsTrue(e, "essential"));
    }
}
