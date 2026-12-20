using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Lab.Stubs;

// ⚠ بديل مؤقت لـ NeuroFix.Core.Recipes.RecipeRunner (Task A) بالتوقيع نفسه. يُحذف عند دمج A.

/// <summary>بديل مؤقت لمشغّل الوصفات: قياس قبل ← تنفيذ الدفعة ← قياس بعد ← حكم ← سياسة التراجع.</summary>
public sealed class RecipeRunner
{
    private readonly IRecipePlanExecutor _executor;
    private readonly IReadOnlyDictionary<string, IMetricSampler> _samplers;
    private readonly TimeProvider _time;
    private readonly TimeSpan _gap;

    public RecipeRunner(IRecipePlanExecutor executor, IReadOnlyDictionary<string, IMetricSampler> samplers, TimeProvider time, TimeSpan sampleGap)
    {
        ArgumentNullException.ThrowIfNull(executor);
        ArgumentNullException.ThrowIfNull(samplers);
        ArgumentNullException.ThrowIfNull(time);
        _executor = executor;
        _samplers = samplers;
        _time = time;
        _gap = sampleGap;
    }

    public async Task<IReadOnlyList<RecipeRunResult>> RunBatchAsync(IReadOnlyList<CompiledRecipe> batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var results = new RecipeRunResult?[batch.Count];
        var runnable = new List<int>();
        for (var i = 0; i < batch.Count; i++)
        {
            var c = batch[i];
            if (!_samplers.TryGetValue(c.Recipe.Verify.Metric, out var s) || s.Metric.Direction != c.Recipe.Verify.Direction)
            {
                results[i] = Result(c, RecipeOutcome.Rejected, Empty(c), null, "recipe.metric_unavailable");
            }
            else if (c.Plan.Steps.Count == 0)
            {
                results[i] = Result(c, RecipeOutcome.Rejected, Empty(c), null, "recipe.empty_plan");
            }
            else
            {
                runnable.Add(i);
            }
        }

        if (runnable.Count == 0)
        {
            return results!;
        }

        var keys = runnable.Select(i => batch[i].Recipe.Verify.Metric).Distinct(StringComparer.Ordinal).ToList();
        var before = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            before[k] = await BeforeAfter.SampleAsync(_samplers[k], BeforeAfter.Samples, _gap, _time, ct).ConfigureAwait(false);
        }

        var executions = await _executor.ExecuteAsync([.. runnable.Select(i => batch[i].Plan)], ct).ConfigureAwait(false);

        var after = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        foreach (var k in keys)
        {
            after[k] = await BeforeAfter.SampleAsync(_samplers[k], BeforeAfter.Samples, _gap, _time, ct).ConfigureAwait(false);
        }

        for (var n = 0; n < runnable.Count; n++)
        {
            var i = runnable[n];
            var c = batch[i];
            var exec = executions[n];
            if (!exec.Succeeded)
            {
                results[i] = Result(c, RecipeOutcome.Failed, exec, null, exec.RejectKey);
                continue;
            }

            var k = c.Recipe.Verify.Metric;
            var cmp = BeforeAfter.Compare(_samplers[k].Metric, before[k], after[k]);
            results[i] = await DecideAsync(c, exec, cmp, ct).ConfigureAwait(false);
        }

        return results!;
    }

    public async Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(run);
        var rb = await _executor.RollbackAsync(run.PlanId, ct).ConfigureAwait(false);
        var outcome = rb.Succeeded && rb.RolledBack ? RecipeOutcome.RolledBack : RecipeOutcome.RollbackUnavailable;
        return run with { Outcome = outcome, Execution = rb, ReasonKey = rb.RejectKey };
    }

    private async Task<RecipeRunResult> DecideAsync(CompiledRecipe c, PlanResult exec, Comparison cmp, CancellationToken ct)
    {
        if (cmp.Verdict == Verdict.Improved)
        {
            return Result(c, RecipeOutcome.Improved, exec, cmp, null);
        }

        var policy = c.Recipe.RollbackPolicy;
        if (cmp.Verdict == Verdict.Worse && policy == RollbackPolicy.Auto)
        {
            var rb = await _executor.RollbackAsync(c.Plan.Id, ct).ConfigureAwait(false);
            return Result(c, rb.Succeeded && rb.RolledBack ? RecipeOutcome.RolledBack : RecipeOutcome.RollbackUnavailable, exec, cmp, null);
        }

        if (cmp.Verdict is Verdict.Worse or Verdict.Inconclusive && policy == RollbackPolicy.Ask)
        {
            return Result(c, RecipeOutcome.NeedsUserDecision, exec, cmp, null);
        }

        return Result(c, RecipeOutcome.NoChange, exec, cmp, null);
    }

    private static PlanResult Empty(CompiledRecipe c) => new(c.Plan.Id, false, false, null, []);

    private static RecipeRunResult Result(CompiledRecipe c, RecipeOutcome o, PlanResult exec, Comparison? cmp, string? key) =>
        new(c.Recipe.Id, c.Recipe.Version, c.Plan.Id, o, exec, cmp, key);
}
