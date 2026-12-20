using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Lab.Stubs;

// ⚠ بديل مؤقت لـ PerformanceMetrics (Task B) بالتوقيع نفسه ومفاتيح العقد 2. يُحذف عند دمج B.
// يعيد استخدام الفاحصات الحالية (TempSizeScanner وStartupScanner وPowerPlanScanner) دون نسخ منطقها.

/// <summary>بديل مؤقت لمقاييس الأداء الأربعة بجذور النظام الحقيقية.</summary>
public static class PerformanceMetrics
{
    public static IReadOnlyList<IMetricSampler> CreateAll()
    {
        var folders = TempSizeScanner.DefaultFolders();
        return
        [
            new ScannerSampler(
                new Metric("temp.user_mb", "unit.mb", Direction.LowerIsBetter),
                new TempSizeScanner([.. folders.Where(f => f.Scope == "user_temp")], TimeProvider.System),
                ev => SumBytes(ev) / (1024.0 * 1024.0)),
            new ScannerSampler(
                new Metric("temp.system_mb", "unit.mb", Direction.LowerIsBetter),
                new TempSizeScanner([.. folders.Where(f => f.Scope is "windows_temp" or "update_cache")], TimeProvider.System),
                ev => SumBytes(ev) / (1024.0 * 1024.0)),
            new ScannerSampler(
                new Metric("startup.enabled_count", "unit.count", Direction.LowerIsBetter),
                new StartupScanner(new SystemStartupSource(), TimeProvider.System),
                ev => Number(ev.First(e => e.Kind == "startup.items"), "nonEssentialCount")),
            new ScannerSampler(
                new Metric("power.saver_active", "unit.flag", Direction.LowerIsBetter),
                new PowerPlanScanner(new SystemPowerSchemeProvider(), TimeProvider.System),
                ev => ev.Any(e => e.Kind == "power.plan" && e.Data.GetValueOrDefault("scheme") == "PowerSaver") ? 1 : 0),
        ];
    }

    private static double SumBytes(IReadOnlyList<Evidence> ev) => ev.Sum(e => Number(e, "bytes"));

    private static double Number(Evidence e, string field) =>
        double.Parse(e.Data[field], System.Globalization.CultureInfo.InvariantCulture);

    private sealed class ScannerSampler(Metric metric, IEvidenceCollector collector, Func<IReadOnlyList<Evidence>, double> read)
        : IMetricSampler
    {
        public Metric Metric { get; } = metric;

        public async Task<double> SampleAsync(CancellationToken ct) =>
            read(await collector.CollectAsync(ct).ConfigureAwait(false));
    }
}

/// <summary>
/// ⚠ بديل مؤقت لحقل <c>essential</c> في دليل <c>startup.item</c> (يضيفه Task B داخل StartupScanner).
/// يُحذف عند دمج B. القيمة من <see cref="EssentialStartup.IsEssential"/> نفسها.
/// </summary>
public static class StubStartupEssential
{
    public static IReadOnlyList<Evidence> Augment(IReadOnlyList<Evidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return
        [
            .. evidence.Select(e =>
                e.Kind != "startup.item" || e.Data.ContainsKey("essential") || !e.Data.TryGetValue("name", out var name)
                    ? e
                    : e with
                    {
                        Data = new Dictionary<string, string>(e.Data, StringComparer.Ordinal)
                        {
                            ["essential"] = EssentialStartup.IsEssential(name) ? "true" : "false",
                        },
                    }),
        ];
    }
}
