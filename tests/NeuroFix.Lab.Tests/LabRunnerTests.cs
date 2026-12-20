using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Lab;

namespace NeuroFix.Lab.Tests;

public class LabRunnerTests
{
    private static Task<LabRecipeResult> Run(FakeEngine engine, FakeScenario scenario, RollbackPolicy policy) =>
        new LabRunner(engine).RunAsync(TestData.RecipeFile(policy), scenario, CancellationToken.None);

    [Fact]
    public async Task Happy_path_with_auto_rollback_passes()
    {
        var scenario = new FakeScenario();
        var result = await Run(new FakeEngine(), scenario, RollbackPolicy.Auto);

        Assert.True(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
        Assert.Null(result.FailureKey);
        Assert.Equal("Improved", result.Metric.Verdict);
        Assert.Equal(1300, result.Metric.Before);
        Assert.Equal(1, scenario.CleanupCalls);
    }

    [Fact]
    public async Task Policy_none_passes_with_not_reversible()
    {
        var engine = new FakeEngine { RollbackFunc = r => r with { Execution = TestData.NotReversible() } };
        var result = await Run(engine, new FakeScenario(), RollbackPolicy.None);

        Assert.Equal(LabCheck.NotReversible, result.Checks.Rollback);
        Assert.True(LabVerdict.IsPassed(result, RollbackPolicy.None));
    }

    [Fact]
    public async Task Policy_auto_with_not_reversible_bricks_fails()
    {
        var engine = new FakeEngine { RollbackFunc = r => r with { Execution = TestData.NotReversible() } };
        var result = await Run(engine, new FakeScenario(), RollbackPolicy.Auto);

        Assert.Equal(LabCheck.Fail, result.Checks.Rollback);
        Assert.Equal(LabFailureKeys.RollbackFailed, result.FailureKey);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }

    [Fact]
    public async Task Inconclusive_verdict_fails_lab_through_runner()
    {
        // أساس صفري = لا حكم؛ لا يُحسب نجاحاً حتى لو تحقق السيناريو.
        var engine = new FakeEngine
        {
            RunFunc = c => new RecipeRunResult(c.Recipe.Id, 1, c.Plan.Id, RecipeOutcome.NoChange, TestData.Applied(),
                TestData.Compare(0, 0, Verdict.Inconclusive), null),
        };
        var result = await Run(engine, new FakeScenario(), RollbackPolicy.Auto);

        Assert.Equal("Inconclusive", result.Metric.Verdict);
        Assert.Equal(LabCheck.Fail, result.Checks.Verify);
        Assert.Equal(LabFailureKeys.NotImproved, result.FailureKey);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }

    [Fact]
    public async Task Improved_metric_but_fault_still_present_fails()
    {
        var result = await Run(new FakeEngine(), new FakeScenario { Fixed = false }, RollbackPolicy.Auto);
        Assert.Equal(LabFailureKeys.NotFixed, result.FailureKey);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }

    [Fact]
    public async Task Cleanup_runs_even_when_runner_throws()
    {
        var scenario = new FakeScenario();
        var engine = new FakeEngine { RunFunc = _ => throw new InvalidOperationException("boom") };
        var result = await Run(engine, scenario, RollbackPolicy.Auto);

        Assert.Equal(1, scenario.CleanupCalls);
        Assert.Equal(LabFailureKeys.Exception, result.FailureKey);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }

    [Fact]
    public async Task Inject_failure_is_failure_not_skip_and_still_cleans_up()
    {
        var scenario = new FakeScenario { ThrowOnInject = true };
        var engine = new FakeEngine();
        var result = await Run(engine, scenario, RollbackPolicy.Auto);

        Assert.Equal(LabFailureKeys.InjectUnsupported, result.FailureKey);
        Assert.Equal(0, engine.ScanCalls);
        Assert.Equal(1, scenario.CleanupCalls);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }

    [Fact]
    public async Task Not_detected_and_uncompilable_fail()
    {
        var notDetected = await Run(new FakeEngine { DetectResult = false }, new FakeScenario(), RollbackPolicy.Auto);
        Assert.Equal(LabFailureKeys.NotDetected, notDetected.FailureKey);
        Assert.Equal(LabCheck.Fail, notDetected.Checks.Detect);

        var empty = await Run(new FakeEngine { CompileFunc = _ => null }, new FakeScenario(), RollbackPolicy.Auto);
        Assert.Equal(LabFailureKeys.CompileFailed, empty.FailureKey);
        Assert.Equal(LabCheck.Fail, empty.Checks.Apply);
    }

    [Fact]
    public async Task Side_effects_fail_lab()
    {
        var result = await Run(new FakeEngine(), new FakeScenario { Clean = false }, RollbackPolicy.Auto);
        Assert.Equal(LabFailureKeys.SideEffects, result.FailureKey);
        Assert.False(LabVerdict.IsPassed(result, RollbackPolicy.Auto));
    }
}
