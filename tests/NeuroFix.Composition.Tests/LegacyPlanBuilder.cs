using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Composition.Tests;

/// <summary>
/// ⚠ نسخة مجمّدة من PlanBuilder القديم (م1–م2)، للاختبار فقط: مرجع اختبار التكافؤ
/// <c>Recipe_path_matches_legacy_plan_for_same_evidence</c>. الإنتاج لا يبني خططاً إلا من الوصفات.
/// يبني خطة إصلاح بمعاملات محددة من الأسباب والأدلة. لا يضيف إلا لبنات مسجّلة اقترحتها الأسباب،
/// وكل خطوة تُفحص بـ <see cref="FixParameterValidator"/> قبل إضافتها (خطوة غير صالحة تُهمل وحدها).
/// تنبيه: بيانات الأدلة (أسماء عناصر الإقلاع مثلاً) غير موثوقة؛ تُستخدم كقيم معاملات بعد الفحص فقط.
/// </summary>
public static class LegacyPlanBuilder
{
    public const string ReasonKey = "engine.performance";

    /// <summary>حد أقصى لعناصر الإقلاع في خطة واحدة (الخطة كلها ≤ <see cref="FixPlanValidator.MaxSteps"/>).</summary>
    public const int MaxStartupSteps = 10;

    private const string ScopeParam = "scope";
    private const string NameParam = "name";
    private const string SchemeParam = "scheme";

    public static FixPlan Build(string planId, IReadOnlyList<Cause> causes, IReadOnlyList<Evidence> evidence, IFixRegistry registry)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(planId);
        ArgumentNullException.ThrowIfNull(causes);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(registry);

        var suggested = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cause in causes)
        {
            foreach (var id in cause.SuggestedBrickIds)
            {
                suggested.Add(id);
            }
        }

        var steps = new List<FixStep>();

        if (suggested.Contains(PerformanceBrickIds.CleanTemp))
        {
            TryAdd(steps, registry, PerformanceBrickIds.CleanTemp, ScopeParam, "user");
        }

        if (suggested.Contains(PerformanceBrickIds.CleanSystemTemp))
        {
            TryAdd(steps, registry, PerformanceBrickIds.CleanSystemTemp, ScopeParam, "windows_temp");
            TryAdd(steps, registry, PerformanceBrickIds.CleanSystemTemp, ScopeParam, "update_cache");
        }

        if (suggested.Contains(PerformanceBrickIds.DisableStartup) || suggested.Contains(PerformanceBrickIds.DisableStartupMachine))
        {
            var added = 0;
            foreach (var item in evidence)
            {
                if (added >= MaxStartupSteps)
                {
                    break;
                }

                if (item is null || !string.Equals(item.Kind, "startup.item", StringComparison.Ordinal)
                    || item.Data is null
                    || !item.Data.TryGetValue("name", out var name) || string.IsNullOrWhiteSpace(name)
                    || !item.Data.TryGetValue("location", out var location)
                    || !item.Data.TryGetValue("enabled", out var enabled)
                    || !string.Equals(enabled, "true", StringComparison.Ordinal)
                    || EssentialStartup.IsEssential(name))
                {
                    continue;
                }

                var brickId = location switch
                {
                    "HKCU_Run" or "StartupFolder" => PerformanceBrickIds.DisableStartup,
                    "HKLM_Run" => PerformanceBrickIds.DisableStartupMachine,
                    _ => null,
                };
                if (brickId is not null && TryAdd(steps, registry, brickId, NameParam, name))
                {
                    added++;
                }
            }
        }

        if (suggested.Contains(PerformanceBrickIds.SetPowerPlan) && IsPowerSaver(evidence))
        {
            TryAdd(steps, registry, PerformanceBrickIds.SetPowerPlan, SchemeParam, "balanced");
        }

        if (steps.Count > FixPlanValidator.MaxSteps)
        {
            steps.RemoveRange(FixPlanValidator.MaxSteps, steps.Count - FixPlanValidator.MaxSteps);
        }

        return new FixPlan(planId, steps.AsReadOnly(), ReasonKey);
    }

    private static bool IsPowerSaver(IReadOnlyList<Evidence> evidence) =>
        evidence.Any(e => e is not null
            && string.Equals(e.Kind, "power.plan", StringComparison.Ordinal)
            && e.Data is not null
            && e.Data.TryGetValue("scheme", out var scheme)
            && string.Equals(scheme, "PowerSaver", StringComparison.Ordinal));

    private static bool TryAdd(List<FixStep> steps, IFixRegistry registry, string brickId, string param, string value)
    {
        if (!registry.TryGet(brickId, out var brick))
        {
            return false;
        }

        var args = new Dictionary<string, string>(StringComparer.Ordinal) { [param] = value };
        if (!FixParameterValidator.Validate(brick.Parameters, args).IsValid)
        {
            return false;
        }

        foreach (var existing in steps)
        {
            if (string.Equals(existing.BrickId, brickId, StringComparison.Ordinal)
                && existing.Args.TryGetValue(param, out var v)
                && string.Equals(v, value, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        steps.Add(new FixStep(brickId, args.AsReadOnly()));
        return true;
    }
}
