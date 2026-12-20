using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Performance.Metrics;
using static NeuroFix.Composition.Tests.TestEngine;

namespace NeuroFix.Composition.Tests;

/// <summary>تركيب مسار الوصفات في التطبيق (Task F): المختار ← المحوِّل ← المشغّل، والمنفّذ الإنتاجي.</summary>
public sealed class RecipeCompositionTests
{
    private const long GiB = 1024L * 1024 * 1024;

    private readonly List<string> _calls = [];
    private readonly InMemoryAuditLog _log = new();

    private static List<Evidence> Saver() => [SystemDisk(50), Power("PowerSaver")];

    private static List<Evidence> MachineStartup() =>
        [SystemDisk(50), Power("Balanced"), .. Startup(("Vendor Updater", "HKLM_Run"), ("Cloud Sync", "HKLM_Run"), ("Tray Tool", "HKLM_Run"))];

    [Fact]
    public async Task Pack_without_recipes_yields_no_fixes_and_no_crash()
    {
        var launcher = new FakeLauncher();
        var deps = Deps(EngineDataSourceTests.EverythingWrong(), Registry(_calls), _log, launcher) with { RecipesProvider = () => [] };
        using var engine = new EngineDataSource(deps);

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);
        var perf = await engine.GetPerformanceAsync(CancellationToken.None);
        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Empty(plan.Steps);
        Assert.NotEmpty(perf.Causes); // التشخيص يعمل، لكن لا إصلاح بلا وصفة
        Assert.Empty(result.Steps);
        Assert.Empty(_calls);
        Assert.Empty(launcher.Requests);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public async Task Approved_recipe_ignored_without_consent()
    {
        var approved = BaselineRecipes().Select(r => r with { Status = RecipeStatus.Approved, CanaryPercent = 100 }).ToList();
        const string installId = "0f8fad5b-d9cb-469f-a165-70867728950e";

        var noConsent = Deps(Saver(), Registry(_calls), _log, new FakeLauncher()) with
        {
            RecipesProvider = () => approved,
            DeviceProvider = () => Device(installId, consent: false),
        };
        using (var engine = new EngineDataSource(noConsent))
        {
            Assert.Empty((await engine.GetProposedPlanAsync(CancellationToken.None)).Steps);
        }

        var noInstall = noConsent with { DeviceProvider = () => Device(null, consent: true) };
        using (var engine = new EngineDataSource(noInstall))
        {
            Assert.Empty((await engine.GetProposedPlanAsync(CancellationToken.None)).Steps);
        }

        // بموافقة وهوية تثبيت ونسبة 100٪: تُقترح.
        var canary = noConsent with { DeviceProvider = () => Device(installId, consent: true) };
        using (var engine = new EngineDataSource(canary))
        {
            Assert.NotEmpty((await engine.GetProposedPlanAsync(CancellationToken.None)).Steps);
        }

        // والإنتاج لا يعدّ الجهاز ضمن Canary بلا هوية مهما كانت الموافقة.
        Assert.False(DeviceContexts.Current(null, consent: true).CanaryEligible);
        Assert.False(DeviceContexts.Current(installId, consent: false).CanaryEligible);
        Assert.True(DeviceContexts.Current(installId, consent: true).CanaryEligible);
    }

    [Fact]
    public async Task Admin_steps_of_two_recipes_share_one_elevation()
    {
        var launcher = new FakeLauncher();
        List<Evidence> evidence =
        [
            SystemDisk(95),
            Temp("windows_temp", 2 * GiB),
            .. MachineStartup().Skip(2),
        ];
        using var engine = Create(evidence, Registry(_calls), _log, launcher);

        await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        // وصفتا مدير (تنظيف النظام + إقلاع الجهاز) في نافذة UAC واحدة.
        var request = Assert.Single(launcher.Requests);
        Assert.Contains(request.Plan.Steps, s => s.BrickId == PerformanceBrickIds.CleanSystemTemp);
        Assert.Contains(request.Plan.Steps, s => s.BrickId == PerformanceBrickIds.DisableStartupMachine);
        Assert.Null(ElevationEnvelope.TryDeserialize(ElevationEnvelope.Serialize(request))?.Plan.RecipeId);

        // والسجل يربط كل خطوة بخطة وصفتها.
        var planIds = _log.Entries.Select(e => e.PlanId).Distinct().ToList();
        Assert.Equal(2, planIds.Count);
        Assert.All(planIds, id => Assert.EndsWith(EngineDataSource.AdminPlanSuffix, id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Admin_split_keeps_recipe_id_for_single_recipe()
    {
        var launcher = new FakeLauncher();
        using var engine = Create(MachineStartup(), Registry(_calls), _log, launcher);

        await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        var request = Assert.Single(launcher.Requests);
        Assert.Equal("recipe.perf.disable_startup_machine", request.Plan.RecipeId);
        Assert.Equal(3, request.Plan.Steps.Count);

        // المعرّف ينجو من التسلسل عبر الملف إلى المساعد.
        var roundTrip = ElevationEnvelope.TryDeserialize(ElevationEnvelope.Serialize(request));
        Assert.Equal("recipe.perf.disable_startup_machine", roundTrip?.Plan.RecipeId);
    }

    [Fact]
    public async Task Worse_with_auto_rolls_back_local_recipe()
    {
        var worse = new FakeSampler(PerformanceMetricKeys.PowerSaverActive, Direction.LowerIsBetter, 1) { After = 5 };
        using var engine = Create(Saver(), Registry(_calls), _log, new FakeLauncher(), worse);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Contains("apply:" + PerformanceBrickIds.SetPowerPlan, _calls);
        Assert.Contains("rollback:" + PerformanceBrickIds.SetPowerPlan, _calls);
        Assert.Equal(ArabicText().Get(EngineKeys.ResultAutoRolledBack), result.Title);
    }

    [Fact]
    public async Task Worse_admin_recipe_reports_rollback_needs_admin()
    {
        var worse = new FakeSampler(PerformanceMetricKeys.StartupEnabledCount, Direction.LowerIsBetter, 3) { After = 9 };
        var launcher = new FakeLauncher();
        using var engine = Create(MachineStartup(), Registry(_calls), _log, launcher, worse);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Single(launcher.Requests);
        Assert.DoesNotContain(_calls, c => c.StartsWith("rollback:", StringComparison.Ordinal));
        Assert.Equal(ArabicText().Get(EngineKeys.ResultRollbackNeedsAdmin), result.Title);
    }

    [Fact]
    public async Task Inconclusive_with_ask_needs_user_decision_and_keeps_undo()
    {
        var ask = BaselineRecipes().Select(r => r with { RollbackPolicy = RollbackPolicy.Ask }).ToList();
        var zero = new FakeSampler(PerformanceMetricKeys.PowerSaverActive, Direction.LowerIsBetter, 0);
        var deps = Deps(Saver(), Registry(_calls), _log, new FakeLauncher(), zero) with { RecipesProvider = () => ask };
        using var engine = new EngineDataSource(deps);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Equal(ArabicText().Get(EngineKeys.ResultNeedsDecision), result.Title);
        Assert.NotNull(result.PlanId);
        Assert.Contains(result.Steps, s => s.Reversible);
        Assert.True(await engine.UndoPlanAsync(result.PlanId, CancellationToken.None));
        Assert.Contains("rollback:" + PerformanceBrickIds.SetPowerPlan, _calls);
    }

    [Fact]
    public async Task Unknown_metric_rejects_recipe_before_any_execution()
    {
        // بلا مقاييس الوصفات إطلاقاً: لا تنفيذ، ولا رقم يُعرض كأنه مقيس.
        var deps = new EngineDependencies(
            new FakeScanner(Saver()), Rules(), Registry(_calls), _log, new FakeLauncher(), [], TimeProvider.System, TimeSpan.Zero, ArabicText())
        {
            RecipesProvider = BaselineRecipes,
            DeviceProvider = () => Device(),
        };
        using var engine = new EngineDataSource(deps);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Empty(_calls);
        Assert.All(result.Steps, s => Assert.False(s.Succeeded));
    }

    /// <summary>
    /// اختبار التكافؤ قبل حذف PlanBuilder: لسيناريوهات الأدلة الحالية، مسار الوصفات ينتج نفس اللبنات والمعاملات
    /// التي كان PlanBuilder ينتجها (الترتيب قد يختلف). المرجع نسخة مجمّدة في <see cref="LegacyPlanBuilder"/>.
    /// </summary>
    [Fact]
    public void Recipe_path_matches_legacy_plan_for_same_evidence()
    {
        var registry = Registry(_calls);
        List<List<Evidence>> scenarios =
        [
            EngineDataSourceTests.EverythingWrong(),
            EngineDataSourceTests.EverythingWrong("Balanced"),
            Saver(),
            MachineStartup(),
            [SystemDisk(95), Temp("user_temp", 2 * GiB), Temp("windows_temp", 2 * GiB), Temp("update_cache", 2 * GiB)],
            [SystemDisk(40), Temp("user_temp", 3 * GiB), Power("Balanced")],
            [SystemDisk(40), Power("Balanced"), .. Startup(("A1", "HKCU_Run"), ("A2", "StartupFolder"), ("SecurityHealth", "HKLM_Run"), ("x\\..\\y", "HKCU_Run"))],
            [SystemDisk(40), Power("Balanced")],
        ];

        foreach (var evidence in scenarios)
        {
            var causes = RuleEngine.Evaluate(evidence, Rules(), registry);
            var legacy = LegacyPlanBuilder.Build("legacy", causes, evidence, registry).Steps;
            var recipe = RecipeSelector.Select(BaselineRecipes(), causes, evidence, Device(), Suspensions.None)
                .Select((r, i) => RecipeCompiler.Compile(r, evidence, registry, "r" + i))
                .OfType<CompiledRecipe>()
                .SelectMany(c => c.Plan.Steps)
                .ToList();

            Assert.Equal(Canonical(legacy), Canonical(recipe));
        }
    }

    private static List<string> Canonical(IEnumerable<FixStep> steps) =>
        steps.Select(s => s.BrickId + "|" + string.Join(",", s.Args.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + "=" + a.Value)))
            .Order(StringComparer.Ordinal)
            .ToList();
}
