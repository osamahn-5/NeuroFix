using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Repair.Scanners;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Sections.Repair.Metrics;

/// <summary>مفاتيح مقاييس القسم (تستخدمها الوصفات في حقل verify).</summary>
public static class RepairMetricKeys
{
    public const string PrintServiceDown = "svc.print_down";
    public const string AudioServiceDown = "svc.audio_down";
    public const string UpdateServicesDown = "svc.update_down";
    public const string TimeServiceDown = "svc.time_down";
    public const string InstallerServiceDown = "svc.installer_down";
    public const string BluetoothServiceDown = "svc.bluetooth_down";
    public const string PrintStaleFiles = "print.stale_files";
    public const string TimeOffsetSeconds = "time.offset_s";
    public const string UnitFlag = "unit.flag";
    public const string UnitCount = "unit.count";
    public const string UnitSeconds = "unit.seconds";

    public static string ServiceDownKey(string groupId) => "svc." + groupId + "_down";
}

public static class RepairMetrics
{
    public static IReadOnlyList<IMetricSampler> CreateAll()
    {
        var services = new ServiceControl();
        var samplers = new List<IMetricSampler>();
        foreach (var group in RepairServices.Groups)
        {
            samplers.Add(new ServiceGroupDownSampler(group, services));
        }

        samplers.Add(new PrintStaleFilesSampler(SpoolQueueScanner.DefaultSpoolFolder(), TimeProvider.System));
        samplers.Add(new TimeOffsetSampler(new SntpClient()));
        samplers.Add(new Updates.UpdateScanSampler());
        return samplers;
    }
}

/// <summary>علم 1 إن كانت أي خدمة موجودة في المجموعة معطّلة وظيفياً، وإلا 0.</summary>
public sealed class ServiceGroupDownSampler : IMetricSampler
{
    private readonly RepairServiceGroup _group;
    private readonly IServiceControl _services;

    public ServiceGroupDownSampler(RepairServiceGroup group, IServiceControl services)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(services);
        _group = group;
        _services = services;
        Metric = new Metric(RepairMetricKeys.ServiceDownKey(group.Id), RepairMetricKeys.UnitFlag, Direction.LowerIsBetter);
    }

    public Metric Metric { get; }

    public Task<double> SampleAsync(CancellationToken ct)
    {
        var present = false;
        foreach (var service in _group.Services)
        {
            var snapshot = _services.Query(service.Name);
            if (snapshot is null)
            {
                continue;
            }

            present = true;
            if (RepairServices.IsDown(service, snapshot))
            {
                return Task.FromResult(1.0);
            }
        }

        // لا خدمة موجودة = لا قياس صادق؛ نرمي كي تُسجل النتيجة «غير حاسمة» لا «تحسّن».
        return present ? Task.FromResult(0.0) : throw new InvalidOperationException("No service of group is present: " + _group.Id);
    }
}

/// <summary>عدد ملفات الطباعة القديمة العالقة.</summary>
public sealed class PrintStaleFilesSampler : IMetricSampler
{
    private readonly string _folder;
    private readonly TimeProvider _time;

    public PrintStaleFilesSampler(string folder, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(time);
        _folder = folder;
        _time = time;
    }

    public Metric Metric { get; } = new(RepairMetricKeys.PrintStaleFiles, RepairMetricKeys.UnitCount, Direction.LowerIsBetter);

    public Task<double> SampleAsync(CancellationToken ct)
    {
        var count = SpoolQueueScanner.CountStale(_folder, _time.GetUtcNow().UtcDateTime - SpoolQueueScanner.StaleAfter, ct);
        return count < 0
            ? throw new InvalidOperationException("Print spool folder is not accessible.")
            : Task.FromResult((double)count);
    }
}

/// <summary>فرق الساعة بالثواني (قيمة مطلقة) عن خادم الوقت.</summary>
public sealed class TimeOffsetSampler : IMetricSampler
{
    private readonly ISntpClient _sntp;

    public TimeOffsetSampler(ISntpClient sntp)
    {
        ArgumentNullException.ThrowIfNull(sntp);
        _sntp = sntp;
    }

    public Metric Metric { get; } = new(RepairMetricKeys.TimeOffsetSeconds, RepairMetricKeys.UnitSeconds, Direction.LowerIsBetter);

    public async Task<double> SampleAsync(CancellationToken ct)
    {
        var offset = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false);
        return offset is TimeSpan o
            ? Math.Abs(o.TotalSeconds)
            : throw new InvalidOperationException("Time server is not reachable.");
    }
}
