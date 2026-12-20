using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Metrics;

/// <summary>1 إن كانت خطة الطاقة النشطة PowerSaver وإلا 0. تعذّر قراءة الخطة = استثناء (لا يُعدّ 0).</summary>
public sealed class PowerSaverSampler : IMetricSampler
{
    private readonly IEvidenceCollector _collector;

    public PowerSaverSampler(IEvidenceCollector collector)
    {
        ArgumentNullException.ThrowIfNull(collector);
        _collector = collector;
    }

    public Metric Metric { get; } = new(
        PerformanceMetricKeys.PowerSaverActive,
        PerformanceMetricKeys.UnitFlag,
        Direction.LowerIsBetter);

    public async Task<double> SampleAsync(CancellationToken ct)
    {
        var evidence = await _collector.CollectAsync(ct).ConfigureAwait(false);
        var plan = evidence.FirstOrDefault(e => e.Kind == "power.plan")
            ?? throw new InvalidOperationException("Active power plan could not be read.");
        return plan.Data.TryGetValue("scheme", out var scheme) && scheme == "PowerSaver" ? 1 : 0;
    }
}
