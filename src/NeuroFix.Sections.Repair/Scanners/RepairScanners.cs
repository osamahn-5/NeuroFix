using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Sections.Repair.Scanners;

/// <summary>أنواع الأدلة وأسماء حقولها (ثابتة، تستخدمها القواعد والوصفات).</summary>
public static class RepairEvidenceKinds
{
    public const string ServiceGroup = "service.group";
    public const string PrintQueue = "print.queue";
    public const string TimeOffset = "time.offset";
}

/// <summary>جامع أدلة واحد داخل القسم.</summary>
public interface IRepairCollector
{
    bool DeepOnly { get; }

    Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct);
}

internal static class RepairEvidence
{
    public static Evidence Create(string id, SectionId section, string kind, string summary, TimeProvider time, params (string Key, string Value)[] data)
    {
        var map = new Dictionary<string, string>(data.Length, StringComparer.Ordinal);
        foreach (var (key, value) in data)
        {
            map[key] = value;
        }

        return new Evidence(id, section, kind, summary, map, time.GetUtcNow());
    }

    public static string Bool(bool value) => value ? "true" : "false";
}

/// <summary>
/// service.group لكل مجموعة: group، present (وُجدت خدمة واحدة على الأقل)، down (إحداها معطّلة وظيفياً)،
/// downCount. لا يُقرأ إلا أسماء القائمة المغلقة.
/// </summary>
public sealed class ServiceStateScanner : IRepairCollector
{
    private readonly IServiceControl _services;
    private readonly TimeProvider _time;

    public ServiceStateScanner(IServiceControl services, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(time);
        _services = services;
        _time = time;
    }

    public bool DeepOnly => false;

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var list = new List<Evidence>(RepairServices.Groups.Count);
        foreach (var group in RepairServices.Groups)
        {
            ct.ThrowIfCancellationRequested();
            list.Add(Collect(group));
        }

        return Task.FromResult<IReadOnlyList<Evidence>>(list);
    }

    public Evidence Collect(RepairServiceGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        var present = 0;
        var down = 0;
        foreach (var service in group.Services)
        {
            var snapshot = _services.Query(service.Name);
            if (snapshot is null)
            {
                continue;
            }

            present++;
            if (RepairServices.IsDown(service, snapshot))
            {
                down++;
            }
        }

        return RepairEvidence.Create(
            "svc." + group.Id,
            group.Section,
            RepairEvidenceKinds.ServiceGroup,
            "service group " + group.Id,
            _time,
            ("group", group.Id),
            ("present", RepairEvidence.Bool(present > 0)),
            ("down", RepairEvidence.Bool(down > 0)),
            ("downCount", down.ToString(CultureInfo.InvariantCulture)));
    }
}

/// <summary>
/// print.queue: accessible، staleFiles = ملفات طباعة (.SPL/.SHD) أقدم من <see cref="StaleAfter"/>.
/// أسماء الملفات بيانات غير موثوقة: تُعدّ فقط ولا تُحفظ.
/// </summary>
public sealed class SpoolQueueScanner : IRepairCollector
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(10);
    public const int MaxEntries = 10_000;

    private readonly string _spoolFolder;
    private readonly TimeProvider _time;

    public SpoolQueueScanner(string spoolFolder, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(spoolFolder);
        ArgumentNullException.ThrowIfNull(time);
        _spoolFolder = spoolFolder;
        _time = time;
    }

    public bool DeepOnly => false;

    /// <summary>مجلد الطباعة من واجهة المجلدات المعروفة (لا من %WINDIR%).</summary>
    public static string DefaultSpoolFolder()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return system.Length == 0 ? string.Empty : Path.Combine(system, "spool", "PRINTERS");
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var count = CountStale(_spoolFolder, _time.GetUtcNow().UtcDateTime - StaleAfter, ct);
        var evidence = RepairEvidence.Create(
            "print.queue",
            SectionId.Hardware,
            RepairEvidenceKinds.PrintQueue,
            "print queue",
            _time,
            ("accessible", RepairEvidence.Bool(count >= 0)),
            ("staleFiles", Math.Max(count, 0).ToString(CultureInfo.InvariantCulture)));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }

    /// <summary>-1 إن تعذّر الوصول إلى المجلد.</summary>
    public static int CountStale(string folder, DateTime cutoffUtc, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder))
        {
            return -1;
        }

        try
        {
            if (!Directory.Exists(folder))
            {
                return 0;
            }

            var count = 0;
            var seen = 0;
            var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var path in Directory.EnumerateFiles(folder, "*", options))
            {
                ct.ThrowIfCancellationRequested();
                if (++seen > MaxEntries)
                {
                    break;
                }

                if (!IsSpoolFile(path))
                {
                    continue;
                }

                if (File.GetLastWriteTimeUtc(path) <= cutoffUtc)
                {
                    count++;
                }
            }

            return count;
        }
        catch (UnauthorizedAccessException)
        {
            return -1;
        }
        catch (IOException)
        {
            return -1;
        }
    }

    public static bool IsSpoolFile(string path)
    {
        var ext = Path.GetExtension(path);
        return string.Equals(ext, ".SPL", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".SHD", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// time.offset: known، offsetSeconds (قيمة مطلقة مقرّبة) مقارنة بخادم وقت عبر SNTP.
/// فحص عميق فقط لأنه يتصل بالشبكة. فشل الاتصال = known=false (لا تُطلق القاعدة).
/// </summary>
public sealed class TimeOffsetScanner : IRepairCollector
{
    private readonly ISntpClient _sntp;
    private readonly TimeProvider _time;

    public TimeOffsetScanner(ISntpClient sntp, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(sntp);
        ArgumentNullException.ThrowIfNull(time);
        _sntp = sntp;
        _time = time;
    }

    public bool DeepOnly => true;

    public async Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var offset = await _sntp.TryGetOffsetAsync(ct).ConfigureAwait(false);
        var evidence = RepairEvidence.Create(
            "time.offset",
            SectionId.Network,
            RepairEvidenceKinds.TimeOffset,
            "clock offset",
            _time,
            ("known", RepairEvidence.Bool(offset is not null)),
            ("offsetSeconds", offset is TimeSpan o
                ? Math.Round(Math.Abs(o.TotalSeconds)).ToString(CultureInfo.InvariantCulture)
                : "0"));
        return [evidence];
    }
}

/// <summary>فاحص القسم: يجمع أدلة الخدمات والطباعة والوقت.</summary>
public sealed class RepairScanner : IScanner
{
    private readonly IReadOnlyList<IRepairCollector> _collectors;

    public RepairScanner()
        : this(
        [
            new ServiceStateScanner(new ServiceControl(), TimeProvider.System),
            new SpoolQueueScanner(SpoolQueueScanner.DefaultSpoolFolder(), TimeProvider.System),
            new TimeOffsetScanner(new SntpClient(), TimeProvider.System),
            new Updates.UpdateFailuresScanner(new Updates.UpdateEventSource(), TimeProvider.System),
            new Updates.UpdateScanCollector(new Updates.UpdateScanProbe(), Updates.UpdateScanSampler.DefaultIdentity, TimeProvider.System),
        ])
    {
    }

    public RepairScanner(IReadOnlyList<IRepairCollector> collectors)
    {
        ArgumentNullException.ThrowIfNull(collectors);
        _collectors = collectors;
    }

    public SectionId Section => SectionId.Hardware;

    public async Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct)
    {
        // كل جامع معزول: فشل واحد (سجل أحداث متعذّر، بحث تحديث منهار) لا يُسقط أدلة القسم كلها.
        // والجامعات البطيئة (بحث التحديث، خادم الوقت) تعمل بالتوازي.
        LastFailedCount = 0;
        _failed = 0;
        var active = _collectors.Where(c => depth == ScanDepth.Deep || !c.DeepOnly);
        var results = await Task.WhenAll(active.Select(c => Task.Run(() => SafeCollectAsync(c, ct), ct))).ConfigureAwait(false);
        return results.SelectMany(r => r).ToList();
    }

    private int _failed;

    public int LastFailedCount { get; private set; }

    private async Task<IReadOnlyList<Evidence>> SafeCollectAsync(IRepairCollector collector, CancellationToken ct)
    {
        try
        {
            return await collector.CollectAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // بيانات الجهاز غير موثوقة: أي خطأ في جامع = لا أدلة منه فقط.
        catch (Exception)
#pragma warning restore CA1031
        {
            Interlocked.Increment(ref _failed);
            LastFailedCount = _failed;
            return [];
        }
    }
}
