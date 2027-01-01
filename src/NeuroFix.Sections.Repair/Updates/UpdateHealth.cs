using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Repair.Metrics;
using NeuroFix.Sections.Repair.Scanners;

namespace NeuroFix.Sections.Repair.Updates;

/// <summary>
/// قراءة سجل «عميل تحديث ويندوز» بمعرّفات الأحداث فقط (لا نصوص رسائل: بيانات غير موثوقة ولا حاجة لها).
/// فشل: 20 (فشل تثبيت)، 25 (فشل البحث عن تحديثات)، 31 (فشل تنزيل). نجاح: 19 (تثبيت ناجح)، 26 (بحث ناجح).
/// نعدّ مرات الفشل منذ آخر نجاح خلال 14 يوماً: مشكلة قائمة، لا أثر قديم انحل.
/// </summary>
public interface IUpdateEventSource
{
    /// <summary>أحداث (المعرّف، الوقت) خلال النافذة، أو null إن تعذّرت قراءة السجل.</summary>
    IReadOnlyList<(int Id, DateTimeOffset At)>? Read(TimeSpan window);
}

public sealed class UpdateEventSource : IUpdateEventSource
{
    public const string LogName = "Microsoft-Windows-WindowsUpdateClient/Operational";
    internal const int MaxEvents = 5000;

    public IReadOnlyList<(int Id, DateTimeOffset At)>? Read(TimeSpan window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var ms = ((long)window.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        var xpath = "*[System[(EventID=19 or EventID=20 or EventID=25 or EventID=26 or EventID=31) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
        try
        {
            var list = new List<(int, DateTimeOffset)>();
            using var reader = new EventLogReader(new EventLogQuery(LogName, PathType.LogName, xpath));
            for (var e = reader.ReadEvent(); e is not null && list.Count < MaxEvents; e = reader.ReadEvent())
            {
                using (e)
                {
                    if (e.TimeCreated is { } t)
                    {
                        list.Add((e.Id, new DateTimeOffset(t.ToUniversalTime(), TimeSpan.Zero)));
                    }
                }
            }

            return list;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}

public static class UpdateHealth
{
    public const string EvidenceKind = "update.failures";
    public static readonly TimeSpan Window = TimeSpan.FromDays(14);

    private static readonly HashSet<int> FailureIds = [20, 25, 31];
    private static readonly HashSet<int> SuccessIds = [19, 26];

    /// <summary>عدد مرات الفشل بعد آخر نجاح (بترتيب الوقت). المعرّفات الأخرى تُهمل.</summary>
    public static int FailuresSinceLastSuccess(IEnumerable<(int Id, DateTimeOffset At)> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var count = 0;
        foreach (var (id, _) in events.OrderBy(e => e.At))
        {
            if (SuccessIds.Contains(id))
            {
                count = 0;
            }
            else if (FailureIds.Contains(id))
            {
                count++;
            }
        }

        return count;
    }
}

/// <summary>update.failures: known، failures (منذ آخر نجاح خلال 14 يوماً).</summary>
public sealed class UpdateFailuresScanner(IUpdateEventSource source, TimeProvider time) : IRepairCollector
{
    public bool DeepOnly => false;

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var events = source.Read(UpdateHealth.Window);
        var known = events is not null;
        var failures = known ? UpdateHealth.FailuresSinceLastSuccess(events!) : 0;
        var evidence = RepairEvidence.Create(
            "update.failures",
            SectionId.Updates,
            UpdateHealth.EvidenceKind,
            "update.failures",
            time,
            ("known", RepairEvidence.Bool(known)),
            ("failures", failures.ToString(CultureInfo.InvariantCulture)));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }
}

/// <summary>بحث فعلي عن التحديثات عبر واجهة Windows Update الرسمية (COM: Microsoft.Update.Session).</summary>
public interface IUpdateScanProbe
{
    /// <summary>true = نجح البحث، false = فشل، null = تعذّر التشغيل (لا خدمة/انتهت المهلة).</summary>
    bool? TryScan(TimeSpan timeout, CancellationToken ct);
}

public sealed class UpdateScanProbe : IUpdateScanProbe
{
    public bool? TryScan(TimeSpan timeout, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var task = Task.Run(RunSearch, ct);
        try
        {
            return task.Wait(timeout, ct) ? task.Result : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AggregateException)
        {
            return null;
        }
    }

    private static bool RunSearch()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session");
        if (type is null)
        {
            return false;
        }

        try
        {
            dynamic session = Activator.CreateInstance(type)!;
            session.ClientApplicationID = "NeuroFix";
            dynamic searcher = session.CreateUpdateSearcher();
            searcher.Online = true;

            // معيار بحث ثابت من الكود؛ النتيجة التي نستخدمها: هل اكتمل البحث بلا خطأ.
            dynamic result = searcher.Search("IsInstalled=0 and Type='Software'");
            return (int)result.ResultCode == 2; // orcSucceeded
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}

/// <summary>
/// update.scan_failing: 0 إن نجح بحث فعلي عن التحديثات، 1 إن فشل. البحث بطيء (دقائق)، فتُعاد النتيجة نفسها
/// لعيّنات متتالية ما دام مجلد SoftwareDistribution نفسه (نفس وقت الإنشاء) وخلال 15 دقيقة — إعادة الضبط
/// تنشئ مجلداً جديداً فيُجرى بحث جديد حتماً بعد الإصلاح. كل قيمة معروضة نتيجة بحث حقيقي.
/// </summary>
public sealed class UpdateScanSampler(IUpdateScanProbe probe, Func<DateTime?> distributionIdentity) : IMetricSampler
{
    public const string Key = "update.scan_failing";
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(10);
    private readonly object _gate = new();
    private (DateTime? Identity, long At, double Value)? _cached;

    public UpdateScanSampler()
        : this(new UpdateScanProbe(), DefaultIdentity)
    {
    }

    public Metric Metric { get; } = new(Key, RepairMetricKeys.UnitFlag, Direction.LowerIsBetter);

    public Task<double> SampleAsync(CancellationToken ct)
    {
        var identity = distributionIdentity();
        lock (_gate)
        {
            if (_cached is { } c && c.Identity == identity && Environment.TickCount64 - c.At < (long)CacheFor.TotalMilliseconds)
            {
                return Task.FromResult(c.Value);
            }
        }

        var ok = probe.TryScan(ScanTimeout, ct) ?? throw new InvalidOperationException("metric.unavailable");
        var value = ok ? 0.0 : 1.0;
        lock (_gate)
        {
            _cached = (identity, Environment.TickCount64, value);
        }

        return Task.FromResult(value);
    }

    internal static DateTime? DefaultIdentity()
    {
        var path = UpdateComponentPaths.SoftwareDistribution();
        return path is not null && Directory.Exists(path) ? Directory.GetCreationTimeUtc(path) : null;
    }
}

/// <summary>مسارات مكوّنات التحديث من المجلدات المعروفة للنظام فقط (لا متغيرات بيئة يتحكم بها المستخدم).</summary>
public static class UpdateComponentPaths
{
    public static string? SoftwareDistribution()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return windows.Length == 0 ? null : Path.Combine(windows, "SoftwareDistribution");
    }

    public static string? Catroot2()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return system.Length == 0 ? null : Path.Combine(system, "catroot2");
    }
}
