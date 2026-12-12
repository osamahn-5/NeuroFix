using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>مصدر أزمنة المعالج (قابل للتبديل في الاختبار). <c>total</c> = النواة + المستخدم (النواة تشمل الخمول).</summary>
public interface ICpuTimes
{
    bool TryRead(out ulong idle, out ulong total);
}

public sealed class SystemCpuTimes : ICpuTimes
{
    public bool TryRead(out ulong idle, out ulong total)
    {
        if (NativeMethods.GetSystemTimes(out idle, out var kernel, out var user))
        {
            total = kernel + user;
            return true;
        }

        total = 0;
        return false;
    }
}

/// <summary>perf.cpu: متوسط 3 عينات بفاصل 500ms.</summary>
public sealed class CpuScanner : IEvidenceCollector
{
    public const int SampleCount = 3;

    private readonly ICpuTimes _times;
    private readonly TimeProvider _time;
    private readonly TimeSpan _gap;

    public CpuScanner(ICpuTimes times, TimeProvider time, TimeSpan gap)
    {
        ArgumentNullException.ThrowIfNull(times);
        ArgumentNullException.ThrowIfNull(time);
        _times = times;
        _time = time;
        _gap = gap;
    }

    public async Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        if (!_times.TryRead(out var prevIdle, out var prevTotal))
        {
            return [];
        }

        double sum = 0;
        var valid = 0;
        for (var i = 0; i < SampleCount; i++)
        {
            await Task.Delay(_gap, _time, ct).ConfigureAwait(false);
            if (!_times.TryRead(out var idle, out var total))
            {
                continue;
            }

            if (total > prevTotal && idle >= prevIdle)
            {
                var dTotal = (double)(total - prevTotal);
                var dIdle = (double)(idle - prevIdle);
                sum += Math.Clamp((1 - (dIdle / dTotal)) * 100, 0, 100);
                valid++;
            }

            prevIdle = idle;
            prevTotal = total;
        }

        if (valid == 0)
        {
            return [];
        }

        var usage = sum / valid;
        return
        [
            EvidenceFactory.Create(
                "perf.cpu",
                "perf.cpu",
                "استخدام المعالج " + Fmt.D(usage) + "%",
                _time,
                ("usagePercent", Fmt.D(usage))),
        ];
    }
}
