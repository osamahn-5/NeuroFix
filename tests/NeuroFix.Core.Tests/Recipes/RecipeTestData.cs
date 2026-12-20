using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;

namespace NeuroFix.Core.Tests.Recipes;

/// <summary>أدوات مشتركة لاختبارات الوصفات (بدائل وهمية فقط؛ لا شيء يلمس الجهاز).</summary>
internal static class RecipeTestData
{
    // نفس نمط لبنة الإقلاع الحقيقية (StartupDisableBrick.NamePattern).
    public const string StartupNamePattern = @"^[\w .\-()]{1,100}$";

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

    public static string Fixture(params string[] parts) =>
        Path.Combine([RepoRoot(), "tests", "fixtures", "recipes", .. parts]);

    public static Recipe ParseFile(string path, bool inPack)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var reason = RecipeParser.TryParse(doc.RootElement, inPack, out var recipe);
        Assert.Equal(RecipeRejectReason.None, reason);
        return recipe!;
    }

    public static Recipe LabRecipe(string id, RecipeStatus status = RecipeStatus.Active, int? canary = null) =>
        ParseFile(Path.Combine(RepoRoot(), "lab", "recipes", id + ".json"), inPack: false) with
        {
            Status = status,
            CanaryPercent = canary,
        };

    public static Evidence Ev(string kind, params (string Key, string Value)[] data) =>
        new(
            kind + "-" + Guid.NewGuid().ToString("N"),
            SectionId.Performance,
            kind,
            "test",
            data.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal),
            DateTimeOffset.UnixEpoch);

    public static Evidence StartupItem(string name, string location = "HKCU_Run", bool enabled = true, bool essential = false) =>
        Ev(
            "startup.item",
            ("name", name),
            ("location", location),
            ("enabled", enabled ? "true" : "false"),
            ("essential", essential ? "true" : "false"));

    public static Cause CauseOf(string id) => new(id, "k", 1.0, Severity.Medium, [], []);

    public static RecipeStep Step(string brickId, params (string Key, string Value)[] args) =>
        new(brickId, args.ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal), null);

    public static Recipe Simple(
        string id,
        IReadOnlyList<RecipeStep> steps,
        string metric = "m.test",
        RollbackPolicy policy = RollbackPolicy.Auto,
        double threshold = 0.10,
        Direction direction = Direction.LowerIsBetter,
        RecipeStatus status = RecipeStatus.Active,
        int? canary = null,
        IReadOnlyList<string>? problems = null,
        IReadOnlyList<EvidenceMatch>? preconditions = null,
        RecipeApplicability? applicability = null) =>
        new(
            id,
            1,
            problems ?? ["perf.x"],
            preconditions ?? [],
            steps,
            new RecipeVerify(metric, direction, threshold),
            policy,
            applicability ?? new RecipeApplicability(19045, null, ["x64"], []),
            status,
            canary);

    public static FixRegistry Registry(params IFixBrick[] bricks) => new(bricks);

    public static FakeBrick NameBrick(string id, FixLevel level = FixLevel.Safe, bool admin = false) =>
        new(id, level, admin, [new FixParameterSpec("name", ParamType.String, Required: true, Pattern: StartupNamePattern, MaxLength: 100)]);

    public static FakeBrick ScopeBrick(string id, FixLevel level = FixLevel.Safe, bool admin = false) =>
        new(id, level, admin, [new FixParameterSpec("scope", ParamType.Enum, Required: true, AllowedValues: ["user", "windows_temp"])]);

    public static DeviceContext Device(string? installId = "00000000-0000-4000-8000-000000000000", bool canary = true, int build = 19045, string arch = "x64") =>
        new(build, arch, installId, canary);

    public static RecipeCondition Cond(string field, Op op, string? value) => new(field, op, value);
}

/// <summary>مقياس وهمي يعيد قيماً من قائمة بالترتيب (قبل ثم بعد).</summary>
internal sealed class ScriptedSampler(Metric metric, params double[] values) : IMetricSampler
{
    private readonly Queue<double> _values = new(values);

    public Metric Metric { get; } = metric;

    public int Calls { get; private set; }

    public Task<double> SampleAsync(CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(_values.Count > 1 ? _values.Dequeue() : _values.Peek());
    }
}

/// <summary>منفّذ وهمي: يسجّل الخطط والتراجعات ويعيد نتائج مبرمجة.</summary>
internal sealed class FakeRecipeExecutor : IRecipePlanExecutor
{
    public List<IReadOnlyList<FixPlan>> Batches { get; } = [];

    public List<string> Rollbacks { get; } = [];

    public HashSet<string> FailPlans { get; } = new(StringComparer.Ordinal);

    public bool RollbackSucceeds { get; set; } = true;

    public Action? OnExecute { get; set; }

    public Task<IReadOnlyList<PlanResult>> ExecuteAsync(IReadOnlyList<FixPlan> plans, CancellationToken ct)
    {
        Batches.Add(plans);
        OnExecute?.Invoke();
        IReadOnlyList<PlanResult> results = plans
            .Select(p => new PlanResult(p.Id, !FailPlans.Contains(p.Id), FailPlans.Contains(p.Id), null, []))
            .ToList();
        return Task.FromResult(results);
    }

    public Task<PlanResult> RollbackAsync(string planId, CancellationToken ct)
    {
        Rollbacks.Add(planId);
        return Task.FromResult(RollbackSucceeds
            ? new PlanResult(planId, true, true, null, [])
            : new PlanResult(planId, false, false, ExecutionKeys.NothingToRollback, []));
    }
}
