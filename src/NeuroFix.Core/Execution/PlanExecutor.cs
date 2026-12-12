using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Execution;

/// <summary>
/// ينفّذ خطة إصلاح خطوة بخطوة. يتحقق من الخطة كاملة أولاً (رفض = لا تنفيذ + سجل Rejected).
/// عند فشل خطوة: يتراجع عن السابقة بالترتيب العكسي ولا ينفّذ اللاحقة. كل شيء يُسجَّل في سجل التدقيق.
/// </summary>
public sealed class PlanExecutor
{
    private const int AuditReadLimit = 1000;

    private readonly IFixRegistry _registry;
    private readonly IAuditLog _log;
    private readonly TimeProvider _time;

    public PlanExecutor(IFixRegistry registry, IAuditLog log, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(time);
        _registry = registry;
        _log = log;
        _time = time;
    }

    public async Task<PlanResult> ExecuteAsync(FixPlan plan, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // نسخة خاصة مجمّدة قبل التحقق: ما يُفحص هو بالضبط ما يُنفّذ، حتى لو عدّل المستدعي قوائمه
        // أو قواميسه بعد التحقق، أو مرّر قاموساً يعطي قيمة عند العدّ وقيمة أخرى عند الفهرسة.
        plan = Freeze(plan);

        var validation = FixPlanValidator.Validate(plan, _registry);
        if (!validation.IsValid)
        {
            var rejectKey = validation.ErrorKey ?? FixErrorKeys.PlanEmpty;
            var brickId = SafeBrickId(plan, validation.StepIndex);
            await AppendAsync(plan.Id, brickId, "{}", AuditOutcome.Rejected, rejectKey, null, CancellationToken.None)
                .ConfigureAwait(false);
            return new PlanResult(plan.Id, false, false, rejectKey, []);
        }

        var steps = plan.Steps;
        var results = new List<StepResult>(steps.Count);
        var applied = new List<AppliedStep>();

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            _registry.TryGet(step.BrickId, out var brick);
            var args = step.Args ?? new Dictionary<string, string>();
            var argsJson = JsonSerializer.Serialize(args);

            string failKey;
            string? snapshotJson = null;
            try
            {
                ct.ThrowIfCancellationRequested();
                var snapshot = await brick!.CaptureAsync(args, ct).ConfigureAwait(false);
                snapshotJson = JsonSerializer.Serialize(snapshot);
                var outcome = await brick.ApplyAsync(args, ct).ConfigureAwait(false);
                if (outcome.Succeeded)
                {
                    await AppendAsync(plan.Id, step.BrickId, argsJson, AuditOutcome.Applied, outcome.MessageKey, snapshotJson, CancellationToken.None)
                        .ConfigureAwait(false);
                    results.Add(new StepResult(i, step.BrickId, AuditOutcome.Applied, outcome.MessageKey));
                    applied.Add(new AppliedStep(results.Count - 1, brick, snapshot, argsJson));
                    continue;
                }

                failKey = outcome.MessageKey;
            }
            catch (OperationCanceledException)
            {
                failKey = ExecutionKeys.Cancelled;
            }
#pragma warning disable CA1031 // أي استثناء من لبنة يُعامل كفشل خطوة ثم تراجع، ولا يجوز أن يتسرب.
            catch (Exception)
#pragma warning restore CA1031
            {
                failKey = ExecutionKeys.Exception;
            }

            await AppendAsync(plan.Id, step.BrickId, argsJson, AuditOutcome.Failed, failKey, snapshotJson, CancellationToken.None)
                .ConfigureAwait(false);
            results.Add(new StepResult(i, step.BrickId, AuditOutcome.Failed, failKey));

            var rollbackOk = await RollbackAppliedAsync(plan.Id, applied, results).ConfigureAwait(false);

            for (var j = i + 1; j < steps.Count; j++)
            {
                await AppendAsync(plan.Id, steps[j].BrickId, "{}", AuditOutcome.Skipped, ExecutionKeys.SkippedAfterFailure, null, CancellationToken.None)
                    .ConfigureAwait(false);
                results.Add(new StepResult(j, steps[j].BrickId, AuditOutcome.Skipped, ExecutionKeys.SkippedAfterFailure));
            }

            return new PlanResult(plan.Id, false, applied.Count > 0 && rollbackOk, null, results);
        }

        return new PlanResult(plan.Id, true, false, null, results);
    }

    /// <summary>
    /// يتراجع عن خطة نُفّذت سابقاً اعتماداً على اللقطات المحفوظة في السجل، بالترتيب العكسي.
    /// </summary>
    public async Task<PlanResult> RollbackAsync(string planId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(planId);

        var entries = await _log.RecentAsync(AuditReadLimit, ct).ConfigureAwait(false);

        // من الأقدم إلى الأحدث؛ مدخل Applied يُدفع، ومدخل تراجع (RolledBack/Skipped مع لقطة) يلغي أحدث مطابق له.
        var pending = new List<(int Index, AuditEntry Entry)>();
        var ordinal = 0;
        foreach (var entry in entries.Where(e => e.PlanId == planId).OrderBy(e => e.Id))
        {
            if (entry.Outcome == AuditOutcome.Applied)
            {
                pending.Add((ordinal++, entry));
            }
            else if (entry.SnapshotJson is not null
                && entry.Outcome is AuditOutcome.RolledBack or AuditOutcome.Skipped)
            {
                var at = pending.FindLastIndex(p => p.Entry.BrickId == entry.BrickId);
                if (at >= 0)
                {
                    pending.RemoveAt(at);
                }
            }
        }

        if (pending.Count == 0)
        {
            return new PlanResult(planId, false, false, ExecutionKeys.NothingToRollback, []);
        }

        var results = new List<StepResult>(pending.Count);
        var allOk = true;
        var anyRolledBack = false;
        for (var k = pending.Count - 1; k >= 0; k--)
        {
            var (index, entry) = pending[k];
            var (outcome, key) = await RollbackEntryAsync(planId, entry, ct).ConfigureAwait(false);
            results.Add(new StepResult(index, entry.BrickId, outcome, key));
            allOk &= outcome != AuditOutcome.Failed;
            anyRolledBack |= outcome == AuditOutcome.RolledBack;
        }

        return new PlanResult(planId, allOk, anyRolledBack && allOk, null, results);
    }

    private async Task<bool> RollbackAppliedAsync(string planId, List<AppliedStep> applied, List<StepResult> results)
    {
        var ok = true;
        for (var k = applied.Count - 1; k >= 0; k--)
        {
            var step = applied[k];
            var (outcome, key) = await RollbackSnapshotAsync(planId, step.Brick, step.Snapshot, step.ArgsJson, CancellationToken.None)
                .ConfigureAwait(false);
            results[step.ResultIndex] = results[step.ResultIndex] with { Outcome = outcome, MessageKey = key };
            ok &= outcome != AuditOutcome.Failed;
        }

        return ok;
    }

    private async Task<(AuditOutcome Outcome, string Key)> RollbackEntryAsync(string planId, AuditEntry entry, CancellationToken ct)
    {
        Snapshot? snapshot = null;
        try
        {
            snapshot = JsonSerializer.Deserialize<Snapshot>(entry.SnapshotJson ?? string.Empty);
        }
        catch (JsonException)
        {
            // لقطة تالفة: تُعامل كفشل.
        }

        if (snapshot is null
            || !string.Equals(snapshot.BrickId, entry.BrickId, StringComparison.Ordinal)
            || !_registry.TryGet(entry.BrickId, out var brick))
        {
            await AppendAsync(planId, entry.BrickId, entry.ArgsJson, AuditOutcome.Failed, ExecutionKeys.SnapshotInvalid, null, CancellationToken.None)
                .ConfigureAwait(false);
            return (AuditOutcome.Failed, ExecutionKeys.SnapshotInvalid);
        }

        return await RollbackSnapshotAsync(planId, brick, snapshot, entry.ArgsJson, ct).ConfigureAwait(false);
    }

    private async Task<(AuditOutcome Outcome, string Key)> RollbackSnapshotAsync(
        string planId,
        IFixBrick brick,
        Snapshot snapshot,
        string argsJson,
        CancellationToken ct)
    {
        AuditOutcome outcome;
        string key;
        try
        {
            var result = await brick.RollbackAsync(snapshot, ct).ConfigureAwait(false);
            key = result.MessageKey;
            if (result.Succeeded)
            {
                outcome = AuditOutcome.RolledBack;
            }
            else if (string.Equals(key, ExecutionKeys.NotReversible, StringComparison.Ordinal))
            {
                outcome = AuditOutcome.Skipped;
            }
            else
            {
                outcome = AuditOutcome.Failed;
            }
        }
        catch (OperationCanceledException)
        {
            outcome = AuditOutcome.Failed;
            key = ExecutionKeys.Cancelled;
        }
#pragma warning disable CA1031 // فشل تراجع لبنة لا يوقف تراجع بقية الخطوات.
        catch (Exception)
#pragma warning restore CA1031
        {
            outcome = AuditOutcome.Failed;
            key = ExecutionKeys.RollbackFailed;
        }

        var snapshotJson = outcome == AuditOutcome.Failed ? null : JsonSerializer.Serialize(snapshot);
        await AppendAsync(planId, brick.Id, argsJson, outcome, key, snapshotJson, CancellationToken.None)
            .ConfigureAwait(false);
        return (outcome, key);
    }

    /// <summary>
    /// ينسخ الخطوات والمعاملات (بعدّ واحد لكل قاموس) إلى مجموعات جديدة لا يملك المستدعي أي مرجع لها.
    /// قاموس يعطي مفتاحاً مكرراً عند العدّ يُستبدل بخطوة لبنتها مجهولة فتُرفض الخطة كلها.
    /// </summary>
    private static FixPlan Freeze(FixPlan plan)
    {
        if (plan.Steps is null)
        {
            return plan;
        }

        var steps = new List<FixStep>();
        foreach (var step in plan.Steps)
        {
            if (step is null)
            {
                steps.Add(null!);
                continue;
            }

            if (step.Args is null)
            {
                steps.Add(new FixStep(step.BrickId, null!));
                continue;
            }

            var args = new Dictionary<string, string>(StringComparer.Ordinal);
            var duplicate = false;
            foreach (var pair in step.Args)
            {
                if (pair.Key is null || !args.TryAdd(pair.Key, pair.Value))
                {
                    duplicate = true;
                    break;
                }
            }

            steps.Add(duplicate
                ? new FixStep(string.Empty, new Dictionary<string, string>(StringComparer.Ordinal).AsReadOnly())
                : new FixStep(step.BrickId, args.AsReadOnly()));
        }

        return plan with { Steps = steps.AsReadOnly() };
    }

    private static string SafeBrickId(FixPlan plan, int? stepIndex)
    {
        if (stepIndex is int i && plan.Steps is { } steps && i >= 0 && i < steps.Count)
        {
            return steps[i]?.BrickId ?? string.Empty;
        }

        return string.Empty;
    }

    private Task<long> AppendAsync(
        string planId,
        string brickId,
        string argsJson,
        AuditOutcome outcome,
        string reasonKey,
        string? snapshotJson,
        CancellationToken ct) =>
        _log.AppendAsync(
            new AuditEntry(0, _time.GetUtcNow(), planId, brickId, argsJson, outcome, reasonKey, snapshotJson),
            ct);

    private sealed record AppliedStep(int ResultIndex, IFixBrick Brick, Snapshot Snapshot, string ArgsJson);
}
