using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Recipes;

namespace NeuroFix.Composition;

/// <summary>نتيجة خطوة واحدة كما تُعرض وتُسجَّل (فهرسها في خطة الوصفة نفسها).</summary>
internal readonly record struct StepOutcome(AuditOutcome Outcome, string Key);

/// <summary>
/// المنفّذ الإنتاجي لدفعة وصفات: الخطوات العادية لكل خطة محلياً عبر <see cref="PlanExecutor"/> (بمعرّف خطتها
/// و<see cref="FixPlan.RecipeId"/> نفسه)، وخطوات المدير <b>لكل الخطط في طلب رفع صلاحيات واحد</b> (نافذة UAC واحدة).
/// نتائج المساعد تُسجَّل في السجل المحلي بمعرّف خطة كل وصفة + <see cref="EngineDataSource.AdminPlanSuffix"/>.
/// كائن لكل تنفيذ (يحفظ نتائج الخطوات لعرضها بعد انتهاء <see cref="RecipeRunner"/>).
/// </summary>
internal sealed class ProductionRecipePlanExecutor : IRecipePlanExecutor
{
    private const int MaxSnapshotLength = 16 * 1024;

    private readonly IFixRegistry _registry;
    private readonly PlanExecutor _local;
    private readonly IAuditLog _log;
    private readonly IElevationLauncher _launcher;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, StepOutcome[]> _outcomes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adminApplied = new(StringComparer.Ordinal);

    /// <param name="registry">كل اللبنات (لمعرفة أي خطوة تحتاج مديراً).</param>
    /// <param name="localRegistry">اللبنات العادية فقط: التنفيذ المحلي لا يعرف لبنات المدير أصلاً.</param>
    public ProductionRecipePlanExecutor(IFixRegistry registry, IFixRegistry localRegistry, IAuditLog log, IElevationLauncher launcher, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(localRegistry);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(time);
        _registry = registry;
        _local = new PlanExecutor(localRegistry, log, time);
        _log = log;
        _launcher = launcher;
        _time = time;
    }

    /// <summary>عدد طلبات رفع الصلاحيات التي أُرسلت (0 أو 1 لكل دفعة).</summary>
    public int ElevationRequests { get; private set; }

    /// <summary>نتيجة كل خطوة لكل خطة نُفّذت (بفهارس خطة الوصفة).</summary>
    public IReadOnlyDictionary<string, StepOutcome[]> Outcomes => _outcomes;

    public async Task<IReadOnlyList<PlanResult>> ExecuteAsync(IReadOnlyList<FixPlan> plans, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plans);
        var outcomes = new StepOutcome[plans.Count][];
        var localRolledBack = new bool[plans.Count];
        var adminParts = new List<(int Plan, List<int> Steps)>();

        // 1) الخطوات العادية لكل خطة محلياً (لقطة ← تطبيق ← تراجع عكسي عند الفشل).
        for (var p = 0; p < plans.Count; p++)
        {
            var plan = plans[p];
            var o = new StepOutcome[plan.Steps.Count];
            Array.Fill(o, new StepOutcome(AuditOutcome.Skipped, ExecutionKeys.SkippedAfterFailure));
            outcomes[p] = o;

            var localIdx = new List<int>();
            var adminIdx = new List<int>();
            for (var i = 0; i < plan.Steps.Count; i++)
            {
                (IsAdmin(plan.Steps[i].BrickId) ? adminIdx : localIdx).Add(i);
            }

            var localOk = true;
            if (localIdx.Count > 0)
            {
                var localPlan = new FixPlan(plan.Id, localIdx.Select(i => plan.Steps[i]).ToList(), plan.ReasonKey, plan.RecipeId);
                var local = await _local.ExecuteAsync(localPlan, ct).ConfigureAwait(false);
                localRolledBack[p] = local.RolledBack;
                if (local.RejectKey is not null)
                {
                    localOk = false;
                    foreach (var i in localIdx)
                    {
                        o[i] = new StepOutcome(AuditOutcome.Rejected, local.RejectKey);
                    }
                }
                else
                {
                    localOk = local.Succeeded;
                    foreach (var s in local.Steps)
                    {
                        if (s.StepIndex >= 0 && s.StepIndex < localIdx.Count)
                        {
                            o[localIdx[s.StepIndex]] = new StepOutcome(s.Outcome, s.MessageKey);
                        }
                    }
                }
            }

            if (adminIdx.Count > 0)
            {
                if (localOk)
                {
                    adminParts.Add((p, adminIdx));
                }
                else
                {
                    // فشلت المحلية: خطوات المدير لهذه الخطة لا تُرسل، وتُسجَّل «تُخطّيت».
                    await LogAdminAsync(plans[p], adminIdx, o, new string?[adminIdx.Count]).ConfigureAwait(false);
                }
            }
        }

        // 2) خطوات المدير لكل الخطط في طلب واحد.
        if (adminParts.Count > 0)
        {
            await RunElevatedAsync(plans, adminParts, outcomes, ct).ConfigureAwait(false);

            // خطة مختلطة فشل جزء المدير منها: نتراجع عن جزئها المحلي حتى لا تبقى نصف مطبّقة.
            foreach (var (p, adminIdx) in adminParts)
            {
                var o = outcomes[p];
                var adminOk = adminIdx.TrueForAll(i => o[i].Outcome == AuditOutcome.Applied);
                var anyLocalApplied = Enumerable.Range(0, o.Length).Any(i => !adminIdx.Contains(i) && o[i].Outcome == AuditOutcome.Applied);
                if (!adminOk && anyLocalApplied)
                {
                    var rb = await _local.RollbackAsync(plans[p].Id, CancellationToken.None).ConfigureAwait(false);
                    if (rb.RolledBack)
                    {
                        localRolledBack[p] = true;
                        for (var i = 0; i < o.Length; i++)
                        {
                            if (!adminIdx.Contains(i) && o[i].Outcome == AuditOutcome.Applied)
                            {
                                o[i] = o[i] with { Outcome = AuditOutcome.RolledBack };
                            }
                        }
                    }
                }
            }
        }

        var results = new List<PlanResult>(plans.Count);
        for (var p = 0; p < plans.Count; p++)
        {
            var o = outcomes[p];
            _outcomes[plans[p].Id] = o;
            if (o.Any(x => x.Outcome == AuditOutcome.Applied) && plans[p].Steps.Select((s, i) => (s, i)).Any(t => IsAdmin(t.s.BrickId) && o[t.i].Outcome == AuditOutcome.Applied))
            {
                _adminApplied.Add(plans[p].Id);
            }

            var steps = o.Select((x, i) => new StepResult(i, plans[p].Steps[i].BrickId, x.Outcome, x.Key)).ToList();
            var succeeded = o.Length > 0 && Array.TrueForAll(o, x => x.Outcome == AuditOutcome.Applied);
            results.Add(new PlanResult(plans[p].Id, succeeded, localRolledBack[p], null, steps));
        }

        return results;
    }

    /// <summary>
    /// التراجع المحلي فقط. خطة طُبّقت فيها خطوة بصلاحيات مدير لا يُتراجع عنها من التطبيق في هذه المرحلة
    /// (يُعاد <see cref="RecipeKeys.RollbackUnavailable"/>، والواجهة تقول «التراجع يحتاج صلاحيات مدير»).
    /// </summary>
    public async Task<PlanResult> RollbackAsync(string planId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(planId);
        if (_adminApplied.Contains(planId))
        {
            return new PlanResult(planId, false, false, RecipeKeys.RollbackUnavailable, []);
        }

        return await _local.RollbackAsync(planId, ct).ConfigureAwait(false);
    }

    private async Task RunElevatedAsync(IReadOnlyList<FixPlan> plans, List<(int Plan, List<int> Steps)> parts, StepOutcome[][] outcomes, CancellationToken ct)
    {
        var steps = new List<FixStep>();
        var map = new List<(int Plan, int Step)>();
        foreach (var (p, idx) in parts)
        {
            foreach (var i in idx)
            {
                steps.Add(plans[p].Steps[i]);
                map.Add((p, i));
            }
        }

        // وصفة واحدة = معرّفها يبقى على الخطة؛ عدة وصفات في نافذة واحدة = لا معرّف واحد يصفها (null).
        var recipeIds = parts.Select(t => plans[t.Plan].RecipeId).Distinct(StringComparer.Ordinal).ToList();
        var single = parts.Count == 1;
        var combinedId = (single ? plans[parts[0].Plan].Id : "p" + Guid.NewGuid().ToString("N")) + EngineDataSource.AdminPlanSuffix;
        var adminPlan = new FixPlan(combinedId, steps.AsReadOnly(), plans[parts[0].Plan].ReasonKey, recipeIds.Count == 1 ? recipeIds[0] : null);

        var snapshots = new string?[steps.Count];
        var combined = new StepOutcome[steps.Count];
        Array.Fill(combined, new StepOutcome(AuditOutcome.Skipped, ExecutionKeys.SkippedAfterFailure));
        var request = new ElevationRequest(ElevationEnvelope.CurrentVersion, adminPlan, Guid.NewGuid().ToString("N"));
        ElevationRequests++;
        var launch = await _launcher.RunAsync(request, ct).ConfigureAwait(false);
        ApplyElevation(launch, adminPlan, combined, snapshots);

        // كل خطوة تعود إلى خطة وصفتها، وتُسجَّل بمعرّف تلك الخطة + لاحقة المدير.
        for (var k = 0; k < map.Count; k++)
        {
            outcomes[map[k].Plan][map[k].Step] = combined[k];
        }

        foreach (var (p, idx) in parts)
        {
            var snaps = idx.Select(i => snapshots[map.FindIndex(m => m.Plan == p && m.Step == i)]).ToArray();
            await LogAdminAsync(plans[p], idx, outcomes[p], snaps).ConfigureAwait(false);
        }
    }

    /// <summary>الرد يأتي من ملف في مجلد يملكه المستخدم: يُعامل كبيانات غير موثوقة (مفاتيح آمنة فقط، ومعرّف اللبنة من خطتنا).</summary>
    private static void ApplyElevation(ElevationLaunchResult launch, FixPlan adminPlan, StepOutcome[] outcomes, string?[] snapshots)
    {
        if (launch.Status == ElevationLaunchStatus.Cancelled)
        {
            Array.Fill(outcomes, new StepOutcome(AuditOutcome.Skipped, ElevationKeys.Cancelled));
            return;
        }

        if (launch.Status != ElevationLaunchStatus.Completed || launch.Response is null)
        {
            Array.Fill(outcomes, new StepOutcome(AuditOutcome.Failed, SafeKey(launch.ErrorKey ?? ElevationKeys.NoResponse)));
            return;
        }

        var response = launch.Response;
        if (!response.Accepted)
        {
            Array.Fill(outcomes, new StepOutcome(AuditOutcome.Rejected, SafeKey(response.RejectKey ?? ElevationKeys.BadResponse)));
            return;
        }

        foreach (var s in response.Steps)
        {
            if (s.StepIndex < 0 || s.StepIndex >= adminPlan.Steps.Count
                || !string.Equals(s.BrickId, adminPlan.Steps[s.StepIndex].BrickId, StringComparison.Ordinal))
            {
                continue;
            }

            outcomes[s.StepIndex] = new StepOutcome(s.Outcome, SafeKey(s.MessageKey));
            snapshots[s.StepIndex] = s.Outcome == AuditOutcome.Applied && s.SnapshotJson is { Length: <= MaxSnapshotLength }
                ? s.SnapshotJson
                : null;
        }
    }

    private async Task LogAdminAsync(FixPlan plan, List<int> adminIdx, StepOutcome[] outcomes, string?[] snapshots)
    {
        var planId = plan.Id + EngineDataSource.AdminPlanSuffix;
        for (var j = 0; j < adminIdx.Count; j++)
        {
            var step = plan.Steps[adminIdx[j]];
            var outcome = outcomes[adminIdx[j]];
            await _log.AppendAsync(
                new AuditEntry(0, _time.GetUtcNow(), planId, step.BrickId, JsonSerializer.Serialize(step.Args), outcome.Outcome, outcome.Key, snapshots[j]),
                CancellationToken.None).ConfigureAwait(false);
        }
    }

    private bool IsAdmin(string brickId) => _registry.TryGet(brickId, out var b) && b.RequiresAdmin;

    private static string SafeKey(string? key) =>
        ElevationEnvelope.IsSafeToken(key, 128) ? key! : ElevationKeys.BadResponse;
}
