using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Metrics;

/// <summary>مجموع حجم المجلدات المؤقتة المحددة بالميغابايت، مقروءً من أدلة <c>temp.size</c> (المنطق في TempSizeScanner).</summary>
public sealed class TempSizeSampler : IMetricSampler
{
    private const double BytesPerMb = 1024d * 1024d;
    private readonly IReadOnlyList<string> _scopes;
    private readonly IEvidenceCollector _collector;

    public TempSizeSampler(string key, IReadOnlyList<string> scopes, IEvidenceCollector collector)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(collector);
        _scopes = scopes;
        _collector = collector;
        Metric = new Metric(key, PerformanceMetricKeys.UnitMb, Direction.LowerIsBetter);
    }

    public Metric Metric { get; }

    public async Task<double> SampleAsync(CancellationToken ct)
    {
        var evidence = await _collector.CollectAsync(ct).ConfigureAwait(false);
        long total = 0;
        foreach (var scope in _scopes)
        {
            var e = evidence.FirstOrDefault(x => x.Kind == "temp.size" && x.Data.TryGetValue("scope", out var s) && s == scope)
                ?? throw new InvalidOperationException("Missing temp.size evidence for scope: " + scope);
            total += PerformanceMetrics.ReadLong(e, "bytes");
        }

        return total / BytesPerMb;
    }
}
