using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Composition;

/// <summary>مفاتيح المقاييس قبل/بعد.</summary>
public static class MetricKeys
{
    public const string FreeDiskMb = "disk.free_mb";
    public const string UsedMemoryMb = "memory.used_mb";
    public const string UnitMb = "unit.mb";
}

/// <summary>المساحة الحرة على قرص النظام بالميغابايت (الأعلى أفضل).</summary>
public sealed class FreeDiskSampler : IMetricSampler
{
    private const double BytesPerMb = 1024d * 1024d;
    private readonly Func<long> _readFreeBytes;

    public FreeDiskSampler()
        : this(ReadSystemDriveFreeBytes)
    {
    }

    public FreeDiskSampler(Func<long> readFreeBytes)
    {
        ArgumentNullException.ThrowIfNull(readFreeBytes);
        _readFreeBytes = readFreeBytes;
    }

    public Metric Metric { get; } = new(MetricKeys.FreeDiskMb, MetricKeys.UnitMb, Direction.HigherIsBetter);

    public Task<double> SampleAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_readFreeBytes() / BytesPerMb);
    }

    private static long ReadSystemDriveFreeBytes()
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory);
        if (string.IsNullOrEmpty(root))
        {
            throw new IOException("System drive not found.");
        }

        return new DriveInfo(root).AvailableFreeSpace;
    }
}

/// <summary>الذاكرة المستخدمة بالميغابايت (الأقل أفضل).</summary>
public sealed class UsedMemorySampler : IMetricSampler
{
    private const double BytesPerMb = 1024d * 1024d;
    private readonly IMemoryProvider _provider;

    public UsedMemorySampler()
        : this(new SystemMemoryProvider())
    {
    }

    public UsedMemorySampler(IMemoryProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    public Metric Metric { get; } = new(MetricKeys.UsedMemoryMb, MetricKeys.UnitMb, Direction.LowerIsBetter);

    public Task<double> SampleAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_provider.TryGet(out var total, out var available) || total == 0)
        {
            throw new InvalidOperationException("Memory status unavailable.");
        }

        var used = total > available ? total - available : 0;
        return Task.FromResult(used / BytesPerMb);
    }
}
