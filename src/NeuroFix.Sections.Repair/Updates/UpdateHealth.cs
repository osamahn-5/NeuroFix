using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Repair.Metrics;
using NeuroFix.Sections.Repair.Scanners;

namespace NeuroFix.Sections.Repair.Updates;

/// <summary>حدث تحديث: المعرّف والوقت ورمز الخطأ الرقمي إن وُجد (لا نصوص رسائل: بيانات غير موثوقة ولا حاجة لها).</summary>
public readonly record struct UpdateEvent(int Id, DateTimeOffset At, uint? ErrorCode = null);

/// <summary>
/// قراءة سجل «عميل تحديث ويندوز». فشل: 20 (تثبيت)، 25 (بحث)، 31 (تنزيل). نجاح: 19 (تثبيت)، 26 (بحث).
/// </summary>
public interface IUpdateEventSource
{
    /// <summary>أحداث خلال النافذة، أو null إن تعذّرت قراءة السجل.</summary>
    IReadOnlyList<UpdateEvent>? Read(TimeSpan window);
}

public sealed class UpdateEventSource : IUpdateEventSource
{
    /// <summary>رمز الخطأ من أول خاصية: رقم أو نص سداسي صارم ("0x8024402C")؛ أي شيء آخر = لا رمز.</summary>
    internal static uint? ParseErrorCode(object? value) => value switch
    {
        uint u => u,
        int i => unchecked((uint)i),
        long l when l is >= int.MinValue and <= uint.MaxValue => unchecked((uint)l),
        string str when str.Length is > 2 and <= 10 && str.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && uint.TryParse(str.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var h) => h,
        _ => null,
    };

    private static uint? ErrorCodeOf(EventRecord e)
    {
        try
        {
            return e.Id is 20 or 25 or 31 && e.Properties.Count > 0 ? ParseErrorCode(e.Properties[0].Value) : null;
        }
        catch (EventLogException)
        {
            return null;
        }
    }

    public const string LogName = "Microsoft-Windows-WindowsUpdateClient/Operational";
    internal const int MaxEvents = 5000;

    public IReadOnlyList<UpdateEvent>? Read(TimeSpan window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var ms = ((long)window.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        var xpath = "*[System[(EventID=19 or EventID=20 or EventID=25 or EventID=26 or EventID=31) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
        try
        {
            var list = new List<UpdateEvent>();

            // الأحدث أولاً: إن امتلأ الحد نحتفظ بالأحداث الأحدث (الأهم للحكم).
            using var reader = new EventLogReader(new EventLogQuery(LogName, PathType.LogName, xpath) { ReverseDirection = true });
            for (var e = reader.ReadEvent(); e is not null && list.Count < MaxEvents; e = reader.ReadEvent())
            {
                using (e)
                {
                    if (e.TimeCreated is { } t)
                    {
                        list.Add(new UpdateEvent(e.Id, new DateTimeOffset(t.ToUniversalTime(), TimeSpan.Zero), ErrorCodeOf(e)));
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
    /// <summary>أخطاء شبكة/اتصال (ليست عطلاً في مكوّنات التحديث): WU_E_PT_* (0x8024402x/0x8024401x) وWININET (0x80072Exx/0x80072Fxx).</summary>
    public static bool IsNetworkError(uint code) =>
        (code & 0xFFFFFFF0) is 0x80244020 or 0x80244010 or 0x80244000
        || (code & 0xFFFFFF00) is 0x80072E00 or 0x80072F00;

    public const string EvidenceKind = "update.failures";
    public const int FailureThreshold = 3;
    public static readonly TimeSpan Window = TimeSpan.FromDays(14);

    /// <summary>
    /// إخفاقات قائمة: فشل التثبيت (20) بعد آخر تثبيت ناجح (19)، وفشل البحث/التنزيل (25/31) بعد آخر بحث ناجح (26).
    /// نجاح البحث لا يصفّر إخفاقات التثبيت. أخطاء الشبكة لا تُحسب (جهاز غير متصل ليس عطلاً في التحديث).
    /// </summary>
    public static int FailuresSinceLastSuccess(IEnumerable<UpdateEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var install = 0;
        var scan = 0;
        foreach (var e in events.OrderBy(e => e.At))
        {
            if (e.ErrorCode is { } code && IsNetworkError(code))
            {
                continue;
            }

            switch (e.Id)
            {
                case 19: install = 0; break;
                case 20: install++; break;
                case 26: scan = 0; break;
                case 25 or 31: scan++; break;
            }
        }

        return install + scan;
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
            ("failures", failures.ToString(CultureInfo.InvariantCulture)),
            ("failing", RepairEvidence.Bool(known && failures >= UpdateHealth.FailureThreshold)));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }
}

/// <summary>
/// فحص عميق فقط: بحث فعلي عن التحديثات. ثبت في المختبر أن بعض الأعطال (قاعدة التحديث متعذّرة) تُفشل البحث
/// دون أن يسجّل ويندوز حدث فشل، فالسجل وحده لا يكفي. الدليل من النوع نفسه (update.failures) بحقل failing،
/// والقاعدة تأخذ أقوى دليل. أخطاء الشبكة = known=false (لا حكم).
/// </summary>
public sealed class UpdateScanCollector(IUpdateScanProbe probe, Func<DateTime?> distributionIdentity, TimeProvider time) : IRepairCollector
{
    public bool DeepOnly => true;

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var ok = UpdateScanCache.Scan(probe, distributionIdentity(), ct);
        var evidence = RepairEvidence.Create(
            "update.scan",
            SectionId.Updates,
            UpdateHealth.EvidenceKind,
            "update.scan",
            time,
            ("known", RepairEvidence.Bool(ok is not null)),
            ("failing", RepairEvidence.Bool(ok == false)));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }
}

/// <summary>
/// نتيجة آخر بحث حقيقي مشتركة بين الفحص والقياس (البحث بطيء): صالحة 15 دقيقة ما دام مجلد SoftwareDistribution
/// نفسه (وقت إنشائه). إعادة الضبط تنشئ مجلداً جديداً فيُجرى بحث جديد حتماً.
/// </summary>
internal static class UpdateScanCache
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromMinutes(5);
    private static readonly object Gate = new();
    private static (Type Probe, DateTime? Identity, long At, bool Result)? _last;

    public static bool? Scan(IUpdateScanProbe probe, DateTime? identity, CancellationToken ct)
    {
        var type = probe.GetType();
        lock (Gate)
        {
            if (_last is { } hit && hit.Probe == type && hit.Identity == identity
                && Environment.TickCount64 - hit.At < (long)CacheFor.TotalMilliseconds)
            {
                return hit.Result;
            }
        }

        // «لا قياس» (null) لا يُخزَّن: المحاولة التالية تبحث من جديد.
        var result = probe.TryScan(ScanTimeout, ct);
        lock (Gate)
        {
            _last = result is { } r ? (type, identity, Environment.TickCount64, r) : null;
        }

        return result;
    }

    internal static void Reset()
    {
        lock (Gate)
        {
            _last = null;
        }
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

    private static bool? RunSearch()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session");
        if (type is null)
        {
            return null; // المكوّن غير متاح: «لا قياس»، لا «فشل».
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
        catch (System.Runtime.InteropServices.COMException ex)
        {
            // انقطاع الشبكة أو الخادم ليس عطلاً في مكوّنات التحديث: «لا قياس» كي لا يظهر «تحسّن» كاذب لاحقاً.
            return UpdateHealth.IsNetworkError(unchecked((uint)ex.HResult)) ? null : false;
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

    public UpdateScanSampler()
        : this(new UpdateScanProbe(), DefaultIdentity)
    {
    }

    public Metric Metric { get; } = new(Key, RepairMetricKeys.UnitFlag, Direction.LowerIsBetter);

    public Task<double> SampleAsync(CancellationToken ct)
    {
        var ok = UpdateScanCache.Scan(probe, distributionIdentity(), ct) ?? throw new InvalidOperationException("metric.unavailable");
        return Task.FromResult(ok ? 0.0 : 1.0);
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
