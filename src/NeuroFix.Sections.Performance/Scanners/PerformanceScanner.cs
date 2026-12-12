using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>كل مصادر الفحص (قابلة للتبديل بوهمية في الاختبار).</summary>
public sealed record ScannerSources(
    ICpuTimes Cpu,
    TimeSpan CpuGap,
    IMemoryProvider Memory,
    IDriveProvider Drives,
    IStartupSource Startup,
    IReadOnlyList<TempFolder> TempFolders,
    IPowerSchemeProvider Power,
    IProcessSource Processes)
{
    public static ScannerSources Real() => new(
        new SystemCpuTimes(),
        TimeSpan.FromMilliseconds(500),
        new SystemMemoryProvider(),
        new SystemDriveProvider(),
        new SystemStartupSource(),
        TempSizeScanner.DefaultFolders(),
        new SystemPowerSchemeProvider(),
        new SystemProcessSource());
}

/// <summary>فاحص قسم الأداء والتخزين. Light = cpu + memory + disk؛ Deep = الكل.</summary>
public sealed class PerformanceScanner : IScanner
{
    private readonly List<IEvidenceCollector> _light;
    private readonly List<IEvidenceCollector> _deepOnly;

    public PerformanceScanner()
        : this(TimeProvider.System, ScannerSources.Real())
    {
    }

    public PerformanceScanner(TimeProvider time, ScannerSources sources)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sources);
        _light =
        [
            new CpuScanner(sources.Cpu, time, sources.CpuGap),
            new MemoryScanner(sources.Memory, time),
            new DiskScanner(sources.Drives, time),
        ];
        _deepOnly =
        [
            new StartupScanner(sources.Startup, time),
            new TempSizeScanner(sources.TempFolders, time),
            new PowerPlanScanner(sources.Power, time),
            new TopProcessScanner(sources.Processes, time),
        ];
    }

    public SectionId Section => SectionId.Performance;

    public async Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct)
    {
        var collectors = depth == ScanDepth.Deep ? _light.Concat(_deepOnly) : _light;
        var results = await Task.WhenAll(collectors.Select(c => c.CollectAsync(ct))).ConfigureAwait(false);
        return results.SelectMany(r => r).ToList();
    }
}
