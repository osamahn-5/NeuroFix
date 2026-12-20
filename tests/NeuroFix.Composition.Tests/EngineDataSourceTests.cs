using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;
using NeuroFix.Sections.Performance.Fixes;
using static NeuroFix.Composition.Tests.TestEngine;

namespace NeuroFix.Composition.Tests;

public class EngineDataSourceTests
{
    private static readonly string[] UserBricksOnly =
    [
        PerformanceBrickIds.CleanTemp,
        PerformanceBrickIds.DisableStartup,
        PerformanceBrickIds.SetPowerPlan,
    ];

    private static readonly string[] AdminBrickIds =
    [
        PerformanceBrickIds.CleanSystemTemp,
        PerformanceBrickIds.DisableStartupMachine,
    ];

    private static readonly string[] PowerOnly = [PerformanceBrickIds.SetPowerPlan];
    private static readonly string[] NoEvidence = [];

    private readonly List<string> _calls = [];
    private readonly InMemoryAuditLog _log = new();

    private const long GiB = 1024L * 1024 * 1024;

    // قرص ممتلئ + مجلدات مؤقتة كبيرة + 4 عناصر إقلاع (2 للمستخدم، 2 للجهاز) + أحدها اسمه غير صالح + موفّر الطاقة.
    internal static List<Evidence> EverythingWrong(string scheme = "PowerSaver") =>
    [
        SystemDisk(95),
        Power(scheme),
        Temp("user_temp", 2 * GiB),
        Temp("windows_temp", 2 * GiB),
        Temp("update_cache", GiB / 2),
        .. Startup(
            ("Chat App", "HKCU_Run"),
            ("Recorder", "StartupFolder"),
            ("Vendor Updater", "HKLM_Run"),
            ("Cloud Sync", "HKLM_Run"),
            ("bad;name", "HKCU_Run"),
            ("SecurityHealth", "HKLM_Run")),
    ];

    [Fact]
    public async Task Plan_contains_only_registered_bricks()
    {
        // سجل بلا لبنات المدير: لا خطوات مدير في الخطة إطلاقاً.
        using var engine = Create(EverythingWrong(), Registry(_calls, UserBricksOnly), _log, new FakeLauncher());

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);

        Assert.NotEmpty(plan.Steps);
        Assert.False(plan.NeedsUac);
        Assert.All(plan.Steps, s => Assert.False(s.RequiresAdmin));

        // وعلى مستوى FixPlan نفسها (مسار الوصفات): كل خطوة مسجلة وتجتاز المدقق.
        var registry = Registry(_calls);
        var userOnly = Registry(_calls, UserBricksOnly);
        var causes = RuleEngine.Evaluate(EverythingWrong(), Rules(), userOnly);
        var compiled = RecipeSelector.Select(BaselineRecipes(), causes, EverythingWrong(), Device(), Suspensions.None)
            .Select((r, i) => RecipeCompiler.Compile(r, EverythingWrong(), userOnly, "p1-r" + i))
            .OfType<CompiledRecipe>()
            .ToList();
        Assert.NotEmpty(compiled);
        Assert.All(compiled, c =>
        {
            Assert.All(c.Plan.Steps, s => Assert.Contains(s.BrickId, UserBricksOnly));
            Assert.True(FixPlanValidator.Validate(c.Plan, registry).IsValid);
            Assert.Equal(c.Recipe.Id, c.Plan.RecipeId);
        });

        // الاسم غير الصالح والعنصر الأساسي لا يدخلان الخطة.
        var steps = compiled.SelectMany(c => c.Plan.Steps).ToList();
        Assert.DoesNotContain(steps, s => s.Args.Values.Contains("bad;name"));
        Assert.DoesNotContain(steps, s => s.Args.Values.Contains("SecurityHealth"));
        Assert.DoesNotContain(plan.Steps, s => s.Title.Contains("SecurityHealth", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Power_step_only_when_power_saver()
    {
        using var balanced = Create(EverythingWrong("Balanced"), Registry(_calls), _log, new FakeLauncher());
        using var saver = Create(EverythingWrong("PowerSaver"), Registry(_calls), _log, new FakeLauncher());

        // سبب مصطنع بمعرّف قاعدة الطاقة رغم أن الخطة الحالية «متوازن»: الشرط المسبق يمنع الوصفة.
        Cause[] fakeCause = [new("perf.power_saver", "t", 1, Severity.Medium, NoEvidence, PowerOnly)];
        var forced = RecipeSelector.Select(BaselineRecipes(), fakeCause, EverythingWrong("Balanced"), Device(), Suspensions.None);
        Assert.Empty(forced);

        var balancedPlan = await balanced.GetProposedPlanAsync(CancellationToken.None);
        var saverPlan = await saver.GetProposedPlanAsync(CancellationToken.None);
        var powerTitle = ArabicText().Get(EngineKeys.StepPowerBalanced);

        Assert.DoesNotContain(balancedPlan.Steps, s => s.Title == powerTitle);
        Assert.Single(saverPlan.Steps, s => s.Title == powerTitle);
    }

    [Fact]
    public async Task Dry_run_executes_nothing()
    {
        var launcher = new FakeLauncher();
        var sampler = new FakeSampler(MetricKeys.FreeDiskMb, Direction.HigherIsBetter, 1000);
        using var engine = Create(EverythingWrong(), Registry(_calls), _log, launcher, sampler);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: true, CancellationToken.None);

        Assert.Empty(_calls);
        Assert.Empty(launcher.Requests);
        Assert.Empty(_log.Entries);
        Assert.Equal(0, sampler.Samples);
        Assert.Null(result.PlanId);
        Assert.NotEmpty(result.Steps);
        Assert.All(result.Metrics, m => Assert.True(m.Pending));
    }

    [Fact]
    public async Task Admin_steps_go_to_launcher_in_one_batch()
    {
        var launcher = new FakeLauncher();
        using var engine = Create(EverythingWrong(), Registry(_calls), _log, launcher);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        var request = Assert.Single(launcher.Requests);
        Assert.All(request.Plan.Steps, s => Assert.Contains(s.BrickId, AdminBrickIds));
        Assert.Equal(4, request.Plan.Steps.Count); // windows_temp + update_cache + جهازان من HKLM
        Assert.EndsWith(EngineDataSource.AdminPlanSuffix, request.Plan.Id, StringComparison.Ordinal);
        Assert.True(FixPlanValidator.Validate(request.Plan, Registry(_calls)).IsValid);
        Assert.Null(request.Plan.RecipeId); // وصفتان في نافذة واحدة: لا معرّف واحد يصفهما

        // لبنات المدير لا تُنفَّذ محلياً أبداً؛ العادية نعم.
        Assert.DoesNotContain(_calls, c => c.EndsWith(PerformanceBrickIds.CleanSystemTemp, StringComparison.Ordinal));
        Assert.DoesNotContain(_calls, c => c.EndsWith(PerformanceBrickIds.DisableStartupMachine, StringComparison.Ordinal));
        Assert.Contains("apply:" + PerformanceBrickIds.CleanTemp, _calls);
        Assert.Contains("apply:" + PerformanceBrickIds.SetPowerPlan, _calls);

        // نتائج المساعد تُسجَّل في السجل المحلي بمعرّف خطة كل وصفة + لاحقة المدير.
        var adminEntries = _log.Entries.Where(e => e.PlanId.EndsWith(EngineDataSource.AdminPlanSuffix, StringComparison.Ordinal)).ToList();
        Assert.Equal(4, adminEntries.Count(e => e.Outcome == AuditOutcome.Applied));
        Assert.Equal(2, adminEntries.Select(e => e.PlanId).Distinct().Count());
        Assert.All(result.Steps, s => Assert.True(s.Succeeded));
        Assert.Contains(result.Steps, s => s.UndoNeedsAdmin);
    }

    [Fact]
    public async Task Uac_cancel_marks_admin_steps_skipped()
    {
        var launcher = new FakeLauncher { Cancel = true };
        using var engine = Create(EverythingWrong(), Registry(_calls), _log, launcher);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Single(launcher.Requests);
        var adminEntries = _log.Entries.Where(e => e.PlanId.EndsWith(EngineDataSource.AdminPlanSuffix, StringComparison.Ordinal)).ToList();
        Assert.Equal(4, adminEntries.Count);
        Assert.All(adminEntries, e =>
        {
            Assert.Equal(AuditOutcome.Skipped, e.Outcome);
            Assert.Equal(ElevationKeys.Cancelled, e.ReasonKey);
        });

        // الخطوات العادية نُفّذت، والنتيجة «جزئية» وفيها 4 خطوات لم تنجح.
        Assert.Contains("apply:" + PerformanceBrickIds.CleanTemp, _calls);
        Assert.Equal(4, result.Steps.Count(s => !s.Succeeded));
        Assert.Equal(ArabicText().Get(EngineKeys.ResultPartial), result.Title);
    }

    [Fact]
    public async Task Health_maps_from_real_causes()
    {
        // قرص ممتلئ (High، ثقة 1) + إقلاع ثقيل (Medium، ثقة 1) ⇒ 100 − 12 − 6 = 82 «جيد».
        List<Evidence> evidence =
        [
            SystemDisk(95),
            Memory(40),
            Power("Balanced"),
            .. Startup(("A1", "HKCU_Run"), ("A2", "HKCU_Run"), ("A3", "HKCU_Run")),
        ];
        using var engine = Create(evidence, Registry(_calls), _log, new FakeLauncher());

        var home = await engine.GetHomeAsync(CancellationToken.None);
        var perf = await engine.GetPerformanceAsync(CancellationToken.None);

        Assert.Equal(82, home.Health.Score);
        Assert.Equal("Band_Good", home.Health.BandKey);
        Assert.Equal(2, home.Health.Issues);
        Assert.Equal(0, home.Health.Critical);
        Assert.NotNull(home.TopCause);
        Assert.Equal(EngineKeys.ImpactHigh, home.TopCause.ImpactKey);
        Assert.Equal(1.0, home.TopCause.Confidence);
        Assert.Contains("C:", home.TopCause.Title, StringComparison.Ordinal);
        Assert.Contains("95%", home.TopCause.Title, StringComparison.Ordinal);
        Assert.Equal(2, perf.Causes.Count);
        Assert.Equal(perf.SafeFixCount, home.Health.SafeFixes);
    }

    [Fact]
    public async Task Execute_then_undo_rolls_back_local_reversible_steps()
    {
        using var engine = Create(EverythingWrong(), Registry(_calls), _log, new FakeLauncher());

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);
        Assert.NotNull(result.PlanId);

        var log = await engine.GetLogAsync("ok", CancellationToken.None);
        Assert.Contains(log, r => r.CanUndo);
        Assert.All(log.Where(r => r.UndoNeedsAdmin), r => Assert.False(r.CanUndo));

        Assert.True(await engine.UndoPlanAsync(result.PlanId, CancellationToken.None));
        Assert.Contains("rollback:" + PerformanceBrickIds.SetPowerPlan, _calls);
        Assert.False(await engine.UndoPlanAsync(result.PlanId + EngineDataSource.AdminPlanSuffix, CancellationToken.None));

        var rolledBack = await engine.GetLogAsync("rolled_back", CancellationToken.None);
        Assert.NotEmpty(rolledBack);
        Assert.Empty(await engine.GetLogAsync("unknown", CancellationToken.None));
    }

    [Fact]
    public void Every_engine_key_exists_in_both_languages()
    {
        var ar = LoadResw("ar-SA");
        var en = LoadResw("en-US");
        var keys = EngineKeys.All().Concat(Rules().Select(r => r.TitleKey)).ToList();

        foreach (var key in keys)
        {
            Assert.True(ar.TryGetValue(key, out var arText) && arText.Length > 0, "مفتاح ناقص في العربية: " + key);
            Assert.True(en.TryGetValue(key, out var enText) && enText.Length > 0, "مفتاح ناقص في الإنجليزية: " + key);
        }
    }
}
