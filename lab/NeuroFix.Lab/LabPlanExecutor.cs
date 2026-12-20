using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;

namespace NeuroFix.Lab;

/// <summary>
/// منفّذ المختبر: كل اللبنات (العادية والمدير) داخل العملية نفسها عبر <see cref="PlanExecutor"/> بسجل تدقيق في الذاكرة.
/// جهاز CI يعمل بصلاحيات مدير، والمختبر يختبر الوصفات لا قناة رفع الصلاحيات (Elevated) التي لها اختباراتها.
/// </summary>
public sealed class LabPlanExecutor : IRecipePlanExecutor
{
    private readonly PlanExecutor _executor;

    public LabPlanExecutor(IFixRegistry registry, TimeProvider time)
    {
        _executor = new PlanExecutor(registry, new LabAuditLog(), time);
    }

    public async Task<IReadOnlyList<PlanResult>> ExecuteAsync(IReadOnlyList<FixPlan> plans, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var results = new List<PlanResult>(plans.Count);
        foreach (var plan in plans)
        {
            results.Add(await _executor.ExecuteAsync(plan, ct).ConfigureAwait(false));
        }

        return results;
    }

    public Task<PlanResult> RollbackAsync(string planId, CancellationToken ct) => _executor.RollbackAsync(planId, ct);
}

/// <summary>سجل تدقيق في الذاكرة للإضافة فقط (يكفي لعمر عملية المختبر).</summary>
internal sealed class LabAuditLog : IAuditLog
{
    private readonly List<AuditEntry> _entries = [];
    private readonly Lock _gate = new();

    public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            var id = _entries.Count + 1L;
            _entries.Add(entry with { Id = id });
            return Task.FromResult(id);
        }
    }

    public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            IReadOnlyList<AuditEntry> recent = [.. _entries.AsEnumerable().Reverse().Take(Math.Max(0, limit))];
            return Task.FromResult(recent);
        }
    }
}
