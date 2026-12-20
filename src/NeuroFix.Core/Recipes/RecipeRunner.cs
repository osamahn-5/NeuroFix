using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Core.Recipes;

/// <summary>
/// ينفّذ دفعة وصفات مُحوَّلة: يقيس قبل ← ينفّذ كل الخطط مرة واحدة ← يقيس بعد ← يحكم لكل وصفة بعتبتها
/// ويطبّق سياسة التراجع. لا يُحسب أي نجاح دون قياس حقيقي (أساس صفري أو قياس ناقص = غير حاسم).
/// تنبيه: وصفتان في دفعة واحدة بنفس المقياس تتشاركان القياس نفسه (التحسن لا يُنسب لإحداهما وحدها).
/// </summary>
public sealed class RecipeRunner
{
    private readonly IRecipePlanExecutor _executor;
    private readonly IReadOnlyDictionary<string, IMetricSampler> _samplers;
    private readonly TimeProvider _time;
    private readonly TimeSpan _sampleGap;

    public RecipeRunner(
        IRecipePlanExecutor executor,
        IReadOnlyDictionary<string, IMetricSampler> samplers,
        TimeProvider time,
        TimeSpan sampleGap)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(samplers);
        ArgumentNullException.ThrowIfNull(time);
        if (sampleGap < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleGap), sampleGap, "Gap must not be negative.");
        }

        _executor = executor;
        _samplers = samplers;
        _time = time;
        _sampleGap = sampleGap;
    }

    public async Task<IReadOnlyList<RecipeRunResult>> RunBatchAsync(IReadOnlyList<CompiledRecipe> batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);

        var results = new RecipeRunResult?[batch.Count];
        var runnable = new List<int>();
        var planIds = new HashSet<string>(StringComparer.Ordinal);

        // 1) فحص كل وصفة قبل أي قياس أو تنفيذ؛ المرفوضة لا تلمس الجهاز.
        for (var i = 0; i < batch.Count; i++)
        {
            var c = batch[i];
            var rejectKey = Precheck(c, planIds);
            if (rejectKey is not null)
            {
                results[i] = Rejected(c, rejectKey);
                continue;
            }

            runnable.Add(i);
        }

        if (runnable.Count == 0)
        {
            return Finish(results);
        }

        // 2) قياسات «قبل» لكل مقياس مطلوب. فشل مقياس = رفض وصفاته دون تنفيذ.
        var before = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        foreach (var key in runnable.Select(i => batch[i].Recipe.Verify.Metric).Distinct(StringComparer.Ordinal))
        {
            var samples = await TrySampleAsync(_samplers[key], ct).ConfigureAwait(false);
            if (samples is not null)
            {
                before[key] = samples;
            }
        }

        var toRun = new List<int>();
        foreach (var i in runnable)
        {
            if (before.ContainsKey(batch[i].Recipe.Verify.Metric))
            {
                toRun.Add(i);
            }
            else
            {
                results[i] = Rejected(batch[i], RecipeKeys.MetricFailed);
            }
        }

        if (toRun.Count == 0)
        {
            return Finish(results);
        }

        // 3) تنفيذ كل الخطط دفعة واحدة (طلب رفع صلاحيات واحد في الإنتاج).
        var plans = toRun.Select(i => batch[i].Plan).ToList().AsReadOnly();
        IReadOnlyList<PlanResult>? executed;
        try
        {
            executed = await _executor.ExecuteAsync(plans, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // خطأ المنفّذ يُعامل كفشل كل الخطط ولا يجوز أن يُحسب نجاحاً.
        catch (Exception)
#pragma warning restore CA1031
        {
            executed = null;
        }

        // 4) قياسات «بعد» للمقاييس التي نجحت خطة واحدة على الأقل منها.
        var succeeded = new bool[toRun.Count];
        for (var k = 0; k < toRun.Count; k++)
        {
            succeeded[k] = executed is not null
                && executed.Count == toRun.Count
                && executed[k] is { } r
                && string.Equals(r.PlanId, plans[k].Id, StringComparison.Ordinal)
                && r.Succeeded;
        }

        var after = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        foreach (var key in toRun.Where((_, k) => succeeded[k]).Select(i => batch[i].Recipe.Verify.Metric).Distinct(StringComparer.Ordinal))
        {
            after[key] = await TrySampleAsync(_samplers[key], ct).ConfigureAwait(false) ?? [];
        }

        // 5) الحكم لكل وصفة بعتبتها وسياسة التراجع.
        for (var k = 0; k < toRun.Count; k++)
        {
            var i = toRun[k];
            var c = batch[i];
            var execution = executed is not null && executed.Count == toRun.Count && executed[k] is not null
                ? executed[k]
                : new PlanResult(c.Plan.Id, false, false, RecipeKeys.ExecutorError, []);

            if (!succeeded[k])
            {
                // المنفّذ تراجع عن الخطة الفاشلة أصلاً.
                results[i] = Result(c, RecipeOutcome.Failed, execution, null, RecipeKeys.ExecutionFailed);
                continue;
            }

            var metric = _samplers[c.Recipe.Verify.Metric].Metric;
            var comparison = BeforeAfter.Compare(metric, before[metric.Key], after[metric.Key], c.Recipe.Verify.Threshold);
            results[i] = await JudgeAsync(c, execution, comparison).ConfigureAwait(false);
        }

        return Finish(results);
    }

    /// <summary>تراجع صريح عن وصفة نُفّذت (للمختبر، أو لقرار المستخدم).</summary>
    public async Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Outcome is RecipeOutcome.Rejected or RecipeOutcome.RolledBack)
        {
            return run with { Outcome = RecipeOutcome.RollbackUnavailable, ReasonKey = RecipeKeys.NothingToRollback };
        }

        var rollback = await TryRollbackAsync(run.PlanId, ct).ConfigureAwait(false);
        return rollback.Succeeded && rollback.RolledBack
            ? run with { Outcome = RecipeOutcome.RolledBack, Execution = rollback, ReasonKey = RecipeKeys.RolledBack }
            : run with { Outcome = RecipeOutcome.RollbackUnavailable, Execution = rollback, ReasonKey = RecipeKeys.RollbackUnavailable };
    }

    private string? Precheck(CompiledRecipe? c, HashSet<string> planIds)
    {
        if (c?.Recipe?.Verify is null || c.Plan is null || string.IsNullOrWhiteSpace(c.Plan.Id))
        {
            return RecipeKeys.PlanMismatch;
        }

        if (c.Plan.Steps is null || c.Plan.Steps.Count == 0)
        {
            return RecipeKeys.PlanEmpty;
        }

        if (!string.Equals(c.Plan.RecipeId, c.Recipe.Id, StringComparison.Ordinal))
        {
            return RecipeKeys.PlanMismatch;
        }

        if (!planIds.Add(c.Plan.Id))
        {
            return RecipeKeys.DuplicatePlanId;
        }

        var verify = c.Recipe.Verify;
        if (verify.Metric is null
            || !_samplers.TryGetValue(verify.Metric, out var sampler)
            || sampler?.Metric is null
            || !string.Equals(sampler.Metric.Key, verify.Metric, StringComparison.Ordinal))
        {
            return RecipeKeys.MetricUnknown;
        }

        if (sampler.Metric.Direction != verify.Direction)
        {
            return RecipeKeys.DirectionMismatch;
        }

        if (!double.IsFinite(verify.Threshold) || verify.Threshold <= 0 || verify.Threshold >= 1)
        {
            return RecipeKeys.ThresholdInvalid;
        }

        return null;
    }

    private async Task<RecipeRunResult> JudgeAsync(CompiledRecipe c, PlanResult execution, Comparison comparison)
    {
        var policy = c.Recipe.RollbackPolicy;
        switch (comparison.Verdict)
        {
            case Verdict.Improved:
                return Result(c, RecipeOutcome.Improved, execution, comparison, RecipeKeys.Improved);
            case Verdict.NoChange:
                return Result(c, RecipeOutcome.NoChange, execution, comparison, RecipeKeys.NoChange);
            case Verdict.Inconclusive:
                return policy == RollbackPolicy.Ask
                    ? Result(c, RecipeOutcome.NeedsUserDecision, execution, comparison, RecipeKeys.NeedsUserDecision)
                    : Result(c, RecipeOutcome.NoChange, execution, comparison, RecipeKeys.Inconclusive);
            default: // Worse
                switch (policy)
                {
                    case RollbackPolicy.Auto:
                        // التراجع التلقائي لا يُلغى بإلغاء المستخدم: الجهاز يجب ألا يبقى أسوأ.
                        var rollback = await TryRollbackAsync(c.Plan.Id, CancellationToken.None).ConfigureAwait(false);
                        return rollback.Succeeded && rollback.RolledBack
                            ? Result(c, RecipeOutcome.RolledBack, rollback, comparison, RecipeKeys.RolledBack)
                            : Result(c, RecipeOutcome.RollbackUnavailable, rollback, comparison, RecipeKeys.RollbackUnavailable);
                    case RollbackPolicy.Ask:
                        return Result(c, RecipeOutcome.NeedsUserDecision, execution, comparison, RecipeKeys.NeedsUserDecision);
                    default:
                        return Result(c, RecipeOutcome.NoChange, execution, comparison, RecipeKeys.WorseNotReversible);
                }
        }
    }

    private async Task<PlanResult> TryRollbackAsync(string planId, CancellationToken ct)
    {
        try
        {
            return await _executor.RollbackAsync(planId, ct).ConfigureAwait(false)
                ?? new PlanResult(planId, false, false, RecipeKeys.RollbackUnavailable, []);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // فشل التراجع (مثلاً رفض رفع الصلاحيات) = «التراجع غير متاح»، لا انهيار.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new PlanResult(planId, false, false, RecipeKeys.RollbackUnavailable, []);
        }
    }

    private async Task<IReadOnlyList<double>?> TrySampleAsync(IMetricSampler sampler, CancellationToken ct)
    {
        try
        {
            return await BeforeAfter.SampleAsync(sampler, BeforeAfter.Samples, _sampleGap, _time, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // مقياس فاشل = لا حكم (لا يُحسب نجاحاً)، ولا يُسقط الدفعة.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static RecipeRunResult Rejected(CompiledRecipe? c, string key)
    {
        var planId = c?.Plan?.Id ?? string.Empty;
        return new RecipeRunResult(
            c?.Recipe?.Id ?? string.Empty,
            c?.Recipe?.Version ?? 0,
            planId,
            RecipeOutcome.Rejected,
            new PlanResult(planId, false, false, key, []),
            null,
            key);
    }

    private static RecipeRunResult Result(CompiledRecipe c, RecipeOutcome outcome, PlanResult execution, Comparison? comparison, string key) =>
        new(c.Recipe.Id, c.Recipe.Version, c.Plan.Id, outcome, execution, comparison, key);

    private static System.Collections.ObjectModel.ReadOnlyCollection<RecipeRunResult> Finish(RecipeRunResult?[] results) =>
        results.Select(r => r!).ToList().AsReadOnly();
}
