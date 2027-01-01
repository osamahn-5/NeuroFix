using System.Runtime.InteropServices;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Knowledge;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Performance.Scanners;
using NeuroFix.Sections.Repair.Fixes;
using NeuroFix.Sections.Repair.Metrics;
using NeuroFix.Sections.Repair.Scanners;

namespace NeuroFix.Lab;

/// <summary>
/// كل ما يحتاجه <see cref="LabRunner"/> من التطبيق الحقيقي (الفحص، والقواعد، ومحرك الوصفات)، خلف واجهة واحدة
/// حتى تُختبر خطوات المختبر بلا أي تعديل على الجهاز.
/// </summary>
public interface ILabEngine
{
    LabComputed Compute(Recipe recipe);

    Task<IReadOnlyList<Evidence>> ScanAsync(CancellationToken ct);

    /// <summary>هل يختار التشخيص الحقيقي (القواعد + المختار) هذه الوصفة للأدلة الحالية؟</summary>
    bool Detects(Recipe recipe, IReadOnlyList<Evidence> evidence);

    CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, string planId);

    Task<RecipeRunResult> RunAsync(CompiledRecipe compiled, CancellationToken ct);

    Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct);
}

/// <summary>المحرك الحقيقي: فاحص الأداء، وقواعد الحزمة المضمّنة، ولبنات المكتبة المغلقة، ومحرك الوصفات.</summary>
public sealed class RecipeLabEngine : ILabEngine
{
    private readonly IFixRegistry _registry;
    private readonly IReadOnlyList<DiagnosisRule> _rules;
    private readonly IScanner _scanner;
    private readonly RecipeRunner _runner;
    private readonly DeviceContext _device;

    private RecipeLabEngine(IFixRegistry registry, IReadOnlyList<DiagnosisRule> rules, IScanner scanner, RecipeRunner runner, DeviceContext device)
    {
        _registry = registry;
        _rules = rules;
        _scanner = scanner;
        _runner = runner;
        _device = device;
    }

    /// <summary>ينشئ المحرك بجذور النظام الحقيقية. يُستدعى فقط بعد <see cref="LabSafetyGuard"/>.</summary>
    public static RecipeLabEngine CreateReal()
    {
        var time = TimeProvider.System;
        var registry = new FixRegistry([.. PerformanceFixCatalog.CreateAll(time), .. RepairFixCatalog.CreateAll(time)]);
        var samplers = PerformanceMetrics.CreateAll().Concat(RepairMetrics.CreateAll()).ToDictionary(s => s.Metric.Key, StringComparer.Ordinal);
        var runner = new RecipeRunner(new LabPlanExecutor(registry, time), samplers, time, TimeSpan.FromMilliseconds(250));
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => "other",
        };
        var device = new DeviceContext(Environment.OSVersion.Version.Build, arch, InstallId: null, CanaryEligible: false);
        return new RecipeLabEngine(registry, BaselinePack.Load().Rules, new CompositeScanner([new PerformanceScanner(), new RepairScanner()]), runner, device);
    }

    public LabComputed Compute(Recipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var level = FixLevel.Safe;
        var admin = false;
        var ids = new List<string>();
        foreach (var step in recipe.Steps)
        {
            if (_registry.TryGet(step.BrickId, out var brick))
            {
                level = brick.Level > level ? brick.Level : level;
                admin |= brick.RequiresAdmin;
            }

            if (!ids.Contains(step.BrickId, StringComparer.Ordinal))
            {
                ids.Add(step.BrickId);
            }
        }

        return new LabComputed(Enum.GetName(level) ?? nameof(FixLevel.Safe), admin, ids);
    }

    public async Task<IReadOnlyList<Evidence>> ScanAsync(CancellationToken ct)
    {
        // StartupScanner يضيف الحقل essential بنفسه (Task B)، فالأدلة تُستخدم كما هي.
        return await _scanner.ScanAsync(ScanDepth.Deep, ct).ConfigureAwait(false);
    }

    public bool Detects(Recipe recipe, IReadOnlyList<Evidence> evidence)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var causes = RuleEngine.Evaluate(evidence, _rules, _registry);

        // داخل المختبر فقط: الوصفة تُعامل كـ Active مؤقتاً ليختبر المختار بقية شروطه (الأسباب، والانطباق، والشروط المسبقة).
        var asActive = recipe with { Status = RecipeStatus.Active, CanaryPercent = null };
        return RecipeSelector.Select([asActive], causes, evidence, _device, Suspensions.None)
            .Any(r => string.Equals(r.Id, recipe.Id, StringComparison.Ordinal));
    }

    public CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, string planId) =>
        RecipeCompiler.Compile(recipe, evidence, _registry, planId);

    public async Task<RecipeRunResult> RunAsync(CompiledRecipe compiled, CancellationToken ct) =>
        (await _runner.RunBatchAsync([compiled], ct).ConfigureAwait(false)).Single();

    public Task<RecipeRunResult> RollbackAsync(RecipeRunResult run, CancellationToken ct) => _runner.RollbackAsync(run, ct);
}
