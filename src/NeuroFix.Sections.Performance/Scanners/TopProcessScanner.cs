using System.ComponentModel;
using System.Diagnostics;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

public sealed record ProcessMemory(string Name, long WorkingSetBytes);

public interface IProcessSource
{
    IReadOnlyList<ProcessMemory> Snapshot();
}

/// <summary>يقرأ قائمة العمليات فقط (لا يشغّل شيئاً). أسماء العمليات بيانات غير موثوقة.</summary>
public sealed class SystemProcessSource : IProcessSource
{
    public IReadOnlyList<ProcessMemory> Snapshot()
    {
        var result = new List<ProcessMemory>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    result.Add(new ProcessMemory(process.ProcessName, process.WorkingSet64));
                }
                catch (InvalidOperationException)
                {
                    // العملية انتهت: تُتجاهل.
                }
                catch (Win32Exception)
                {
                    // لا صلاحية: تُتجاهل.
                }
                catch (NotSupportedException)
                {
                    // غير مدعومة: تُتجاهل.
                }
            }
        }

        return result;
    }
}

/// <summary>process.top: أعلى 5 عمليات ذاكرة (name, workingSetMb, rank).</summary>
public sealed class TopProcessScanner : IEvidenceCollector
{
    public const int TopCount = 5;

    private const double BytesPerMb = 1024d * 1024d;

    private readonly IProcessSource _source;
    private readonly TimeProvider _time;

    public TopProcessScanner(IProcessSource source, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(time);
        _source = source;
        _time = time;
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var top = _source.Snapshot()
            .OrderByDescending(p => p.WorkingSetBytes)
            .Take(TopCount)
            .ToList();
        var list = new List<Evidence>(top.Count);
        for (var i = 0; i < top.Count; i++)
        {
            var p = top[i];
            list.Add(EvidenceFactory.Create(
                "process.top:" + Fmt.L(i + 1),
                "process.top",
                "عملية: " + p.Name,
                _time,
                ("name", p.Name),
                ("workingSetMb", Fmt.L((long)(p.WorkingSetBytes / BytesPerMb))),
                ("rank", Fmt.L(i + 1))));
        }

        return Task.FromResult<IReadOnlyList<Evidence>>(list);
    }
}
