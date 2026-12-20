using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Measurement;
using NeuroFix.Lab;
using NeuroFix.Lab.Scenarios;

namespace NeuroFix.Lab.Tests;

/// <summary>أدوات اختبار مشتركة: لا شيء هنا يلمس الجهاز.</summary>
internal static class TestData
{
    public const string RecipeId = "recipe.perf.test_only";
    public const string PlanId = "plan-test";
    public static readonly string Sha = new('a', 64);
    public static readonly Metric Metric = new("temp.user_mb", "unit.mb", Direction.LowerIsBetter);

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }

    public static Recipe Recipe(RollbackPolicy policy) => new(
        RecipeId,
        1,
        ["perf.temp_large"],
        [],
        [new RecipeStep("perf.clean_temp", new Dictionary<string, string>(StringComparer.Ordinal) { ["scope"] = "user" }, null)],
        new RecipeVerify(Metric.Key, Direction.LowerIsBetter, 0.10),
        policy,
        new RecipeApplicability(19045, null, ["x64"], []),
        RecipeStatus.Proposed,
        null);

    public static LabRecipeFile RecipeFile(RollbackPolicy policy) => new("{\"id\":\"" + RecipeId + "\"}", Sha, Recipe(policy));

    public static PlanResult Applied() =>
        new(PlanId, true, false, null, [new StepResult(0, "perf.clean_temp", AuditOutcome.Applied, "fix.perf.cleaned")]);

    public static PlanResult RolledBack() =>
        new(PlanId, true, true, null, [new StepResult(0, "perf.clean_temp", AuditOutcome.RolledBack, "fix.perf.restored")]);

    public static PlanResult NotReversible() =>
        new(PlanId, true, false, null, [new StepResult(0, "perf.clean_temp", AuditOutcome.Skipped, ExecutionKeys.NotReversible)]);

    public static Comparison Compare(double before, double after, Verdict verdict) =>
        new(Metric, before, after, before == 0 ? 0 : (after - before) / before * 100, verdict);

    public static LabRecipeResult Result(string rollback, string verdict) => new(
        RecipeId,
        1,
        "{}",
        Sha,
        new LabComputed("Safe", false, ["perf.clean_temp"]),
        new LabChecks(LabCheck.Pass, LabCheck.Pass, LabCheck.Pass, rollback, LabCheck.Pass),
        new LabMetric(Metric.Key, 100, 10, verdict),
        1234,
        null);
}

/// <summary>محرك وهمي قابل للضبط.</summary>
internal sealed class FakeEngine : ILabEngine
{
    public bool DetectResult { get; set; } = true;

    public Func<Recipe, CompiledRecipe?> CompileFunc { get; set; } =
        r => new CompiledRecipe(r, new FixPlan(TestData.PlanId, [.. r.Steps.Select(s => new FixStep(s.BrickId, s.Args))], "k", r.Id), FixLevel.Safe, false);

    public Func<CompiledRecipe, RecipeRunResult> RunFunc { get; set; } =
        c => new RecipeRunResult(c.Recipe.Id, 1, c.Plan.Id, RecipeOutcome.Improved, TestData.Applied(), TestData.Compare(1300, 100, Verdict.Improved), null);

    public Func<RecipeRunResult, RecipeRunResult> RollbackFunc { get; set; } =
        r => r with { Outcome = RecipeOutcome.RolledBack, Execution = TestData.RolledBack() };

    public int ScanCalls { get; private set; }

    public LabComputed Compute(Recipe recipe) => new("Safe", false, [.. recipe.Steps.Select(s => s.BrickId)]);

    public Task<IReadOnlyList<Evidence>> ScanAsync(CancellationToken ct)
    {
        ScanCalls++;
        return Task.FromResult<IReadOnlyList<Evidence>>([]);
    }

    public bool Detects(Recipe recipe, IReadOnlyList<Evidence> evidence) => DetectResult;

    public CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, string planId) => CompileFunc(recipe);

    public Task<RecipeRunResult> RunAsync(CompiledRecipe compiled, CancellationToken ct) => Task.FromResult(RunFunc(compiled));

    public Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct) => Task.FromResult(RollbackFunc(run));
}

/// <summary>سيناريو وهمي يعدّ الاستدعاءات ولا يلمس شيئاً.</summary>
internal sealed class FakeScenario : ILabScenario
{
    public string RecipeId => TestData.RecipeId;

    public bool ThrowOnInject { get; set; }

    public bool Fixed { get; set; } = true;

    public bool RolledBack { get; set; } = true;

    public bool Clean { get; set; } = true;

    public int InjectCalls { get; private set; }

    public int CleanupCalls { get; private set; }

    public Task InjectAsync(CancellationToken ct)
    {
        InjectCalls++;
        return ThrowOnInject ? throw new InvalidOperationException("inject") : Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct) => Task.FromResult(Fixed);

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct) => Task.FromResult(RolledBack);

    public Task<bool> SideEffectsCleanAsync(CancellationToken ct) => Task.FromResult(Clean);

    public Task CleanupAsync(CancellationToken ct)
    {
        CleanupCalls++;
        return Task.CompletedTask;
    }
}
