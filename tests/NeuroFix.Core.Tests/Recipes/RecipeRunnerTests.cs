using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;
using NeuroFix.Core.Tests.Measurement;
using static NeuroFix.Core.Tests.Recipes.RecipeTestData;

namespace NeuroFix.Core.Tests.Recipes;

public class RecipeRunnerTests
{
    private static readonly Metric MetricA = new("m.a", "unit", Direction.LowerIsBetter);
    private static readonly Metric MetricB = new("m.b", "unit", Direction.LowerIsBetter);

    private static CompiledRecipe Compiled(string id, string metric, RollbackPolicy policy, double threshold = 0.10, Direction direction = Direction.LowerIsBetter)
    {
        var recipe = Simple(id, [Step("b.scope", ("scope", "user"))], metric, policy, threshold, direction);
        var plan = new FixPlan("plan-" + id, [new FixStep("b.scope", new Dictionary<string, string> { ["scope"] = "user" })], RecipeKeys.PlanReason, id);
        return new CompiledRecipe(recipe, plan, FixLevel.Safe, false);
    }

    private static RecipeRunner Runner(FakeRecipeExecutor executor, params IMetricSampler[] samplers) =>
        new(executor, samplers.ToDictionary(s => s.Metric.Key, StringComparer.Ordinal), new ImmediateTimeProvider(), TimeSpan.FromSeconds(1));

    // 3 قياسات قبل ثم 3 بعد.
    private static ScriptedSampler Sampler(Metric m, double before, double after) =>
        new(m, before, before, before, after, after, after);

    [Fact]
    public async Task Worse_with_auto_rolls_back_only_that_recipe()
    {
        var executor = new FakeRecipeExecutor();
        var runner = Runner(executor, Sampler(MetricA, 100, 150), Sampler(MetricB, 100, 50));
        var worse = Compiled("recipe.t.worse", "m.a", RollbackPolicy.Auto);
        var better = Compiled("recipe.t.better", "m.b", RollbackPolicy.Auto);

        var results = await runner.RunBatchAsync([worse, better], CancellationToken.None);

        Assert.Single(executor.Batches);
        Assert.Equal(2, executor.Batches[0].Count);
        Assert.Equal(["plan-recipe.t.worse"], executor.Rollbacks);
        Assert.Equal(RecipeOutcome.RolledBack, results[0].Outcome);
        Assert.Equal(Verdict.Worse, results[0].Comparison!.Verdict);
        Assert.Equal(RecipeOutcome.Improved, results[1].Outcome);
        Assert.Equal("recipe.t.better", results[1].RecipeId);
    }

    [Fact]
    public async Task Worse_with_auto_and_failed_rollback_is_unavailable()
    {
        var executor = new FakeRecipeExecutor { RollbackSucceeds = false };
        var results = await Runner(executor, Sampler(MetricA, 100, 150))
            .RunBatchAsync([Compiled("recipe.t.w", "m.a", RollbackPolicy.Auto)], CancellationToken.None);

        Assert.Equal(RecipeOutcome.RollbackUnavailable, results[0].Outcome);
    }

    [Fact]
    public async Task Worse_with_none_never_rolls_back()
    {
        var executor = new FakeRecipeExecutor();
        var results = await Runner(executor, Sampler(MetricA, 100, 150))
            .RunBatchAsync([Compiled("recipe.t.w", "m.a", RollbackPolicy.None)], CancellationToken.None);

        Assert.Empty(executor.Rollbacks);
        Assert.Equal(RecipeOutcome.NoChange, results[0].Outcome);
        Assert.Equal(RecipeKeys.WorseNotReversible, results[0].ReasonKey);
    }

    [Fact]
    public async Task Inconclusive_with_ask_needs_user_decision()
    {
        // أساس صفري = غير حاسم.
        var executor = new FakeRecipeExecutor();
        var results = await Runner(executor, Sampler(MetricA, 0, 0), Sampler(MetricB, 100, 150))
            .RunBatchAsync(
                [Compiled("recipe.t.i", "m.a", RollbackPolicy.Ask), Compiled("recipe.t.w", "m.b", RollbackPolicy.Ask)],
                CancellationToken.None);

        Assert.Empty(executor.Rollbacks);
        Assert.Equal(RecipeOutcome.NeedsUserDecision, results[0].Outcome);
        Assert.Equal(Verdict.Inconclusive, results[0].Comparison!.Verdict);
        Assert.Equal(RecipeOutcome.NeedsUserDecision, results[1].Outcome);
    }

    [Fact]
    public async Task Inconclusive_with_auto_is_not_success()
    {
        var results = await Runner(new FakeRecipeExecutor(), Sampler(MetricA, 0, 0))
            .RunBatchAsync([Compiled("recipe.t.i", "m.a", RollbackPolicy.Auto)], CancellationToken.None);

        Assert.Equal(RecipeOutcome.NoChange, results[0].Outcome);
        Assert.Equal(RecipeKeys.Inconclusive, results[0].ReasonKey);
    }

    [Fact]
    public async Task Empty_compiled_plan_is_not_run()
    {
        var executor = new FakeRecipeExecutor();
        var sampler = Sampler(MetricA, 100, 50);
        var empty = Compiled("recipe.t.e", "m.a", RollbackPolicy.Auto);
        empty = empty with { Plan = empty.Plan with { Steps = [] } };

        var results = await Runner(executor, sampler).RunBatchAsync([empty], CancellationToken.None);

        Assert.Empty(executor.Batches);
        Assert.Equal(0, sampler.Calls);
        Assert.Equal(RecipeOutcome.Rejected, results[0].Outcome);
        Assert.Equal(RecipeKeys.PlanEmpty, results[0].ReasonKey);
    }

    [Fact]
    public async Task Unknown_metric_rejected_before_any_execution()
    {
        var executor = new FakeRecipeExecutor();
        var results = await Runner(executor, Sampler(MetricA, 100, 50))
            .RunBatchAsync([Compiled("recipe.t.u", "m.unknown", RollbackPolicy.Auto)], CancellationToken.None);

        Assert.Empty(executor.Batches);
        Assert.Equal(RecipeOutcome.Rejected, results[0].Outcome);
        Assert.Equal(RecipeKeys.MetricUnknown, results[0].ReasonKey);
    }

    [Fact]
    public async Task Direction_mismatch_rejected()
    {
        var executor = new FakeRecipeExecutor();
        var results = await Runner(executor, Sampler(MetricA, 100, 50))
            .RunBatchAsync([Compiled("recipe.t.d", "m.a", RollbackPolicy.Auto, direction: Direction.HigherIsBetter)], CancellationToken.None);

        Assert.Empty(executor.Batches);
        Assert.Equal(RecipeKeys.DirectionMismatch, results[0].ReasonKey);
    }

    [Fact]
    public async Task Custom_threshold_used()
    {
        // تحسن 20%: ينجح بعتبة 0.10 ولا ينجح بعتبة 0.30.
        var low = await Runner(new FakeRecipeExecutor(), Sampler(MetricA, 100, 80))
            .RunBatchAsync([Compiled("recipe.t.c", "m.a", RollbackPolicy.Auto, threshold: 0.10)], CancellationToken.None);
        var high = await Runner(new FakeRecipeExecutor(), Sampler(MetricA, 100, 80))
            .RunBatchAsync([Compiled("recipe.t.c", "m.a", RollbackPolicy.Auto, threshold: 0.30)], CancellationToken.None);

        Assert.Equal(RecipeOutcome.Improved, low[0].Outcome);
        Assert.Equal(RecipeOutcome.NoChange, high[0].Outcome);
    }

    [Fact]
    public async Task Failed_plan_is_failed_and_not_judged()
    {
        var executor = new FakeRecipeExecutor();
        var c = Compiled("recipe.t.f", "m.a", RollbackPolicy.Auto);
        executor.FailPlans.Add(c.Plan.Id);

        var results = await Runner(executor, Sampler(MetricA, 100, 50)).RunBatchAsync([c], CancellationToken.None);

        Assert.Equal(RecipeOutcome.Failed, results[0].Outcome);
        Assert.Null(results[0].Comparison);
        Assert.Empty(executor.Rollbacks);
    }

    [Fact]
    public async Task Samples_taken_before_and_after_execution()
    {
        var executor = new FakeRecipeExecutor();
        var sampler = Sampler(MetricA, 100, 50);
        var callsAtExecute = -1;
        executor.OnExecute = () => callsAtExecute = sampler.Calls;

        await Runner(executor, sampler).RunBatchAsync([Compiled("recipe.t.s", "m.a", RollbackPolicy.Auto)], CancellationToken.None);

        Assert.Equal(BeforeAfter.Samples, callsAtExecute);
        Assert.Equal(2 * BeforeAfter.Samples, sampler.Calls);
    }

    [Fact]
    public async Task Duplicate_plan_id_and_recipe_mismatch_rejected()
    {
        var executor = new FakeRecipeExecutor();
        var a = Compiled("recipe.t.a", "m.a", RollbackPolicy.Auto);
        var dup = a with { Recipe = a.Recipe };
        var mismatch = a with { Plan = a.Plan with { Id = "other", RecipeId = "recipe.t.zzz" } };

        var results = await Runner(executor, Sampler(MetricA, 100, 50)).RunBatchAsync([a, dup, mismatch], CancellationToken.None);

        Assert.Equal(RecipeOutcome.Improved, results[0].Outcome);
        Assert.Equal(RecipeKeys.DuplicatePlanId, results[1].ReasonKey);
        Assert.Equal(RecipeKeys.PlanMismatch, results[2].ReasonKey);
        Assert.Single(executor.Batches[0]);
    }

    [Fact]
    public async Task Explicit_rollback_after_success()
    {
        var executor = new FakeRecipeExecutor();
        var runner = Runner(executor, Sampler(MetricA, 100, 50));
        var run = (await runner.RunBatchAsync([Compiled("recipe.t.r", "m.a", RollbackPolicy.Auto)], CancellationToken.None))[0];

        var rolled = await runner.RollbackAsync(run, CancellationToken.None);

        Assert.Equal(RecipeOutcome.RolledBack, rolled.Outcome);
        Assert.Equal(["plan-recipe.t.r"], executor.Rollbacks);

        var again = await runner.RollbackAsync(rolled, CancellationToken.None);
        Assert.Equal(RecipeOutcome.RollbackUnavailable, again.Outcome);
        Assert.Single(executor.Rollbacks);
    }
}
