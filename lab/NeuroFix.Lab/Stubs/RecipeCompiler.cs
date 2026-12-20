using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Lab.Stubs;

// ⚠ بديل مؤقت لـ NeuroFix.Core.Recipes.RecipeCompiler (Task A) بالتوقيع نفسه. يُحذف عند دمج A.

/// <summary>
/// بديل مؤقت لمحوّل الوصفات: القالب يملأ قيمة المعامل كاملة أو لا شيء، وكل خطوة تمر على
/// <see cref="FixParameterValidator"/>؛ الخطوة غير الصالحة تُهمل وحدها.
/// </summary>
public static partial class RecipeCompiler
{
    public static CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, IFixRegistry registry, string planId)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(registry);

        var steps = new List<FixStep>();
        var level = FixLevel.Safe;
        var admin = false;
        foreach (var step in recipe.Steps)
        {
            if (!registry.TryGet(step.BrickId, out var brick))
            {
                return null;
            }

            level = (FixLevel)Math.Max((int)level, (int)brick.Level);
            admin |= brick.RequiresAdmin;

            List<Evidence?> items = step.ForEach is null
                ? [null]
                : evidence.Where(e => ConditionMatcher.MatchesAll(e, step.ForEach.EvidenceKind, step.ForEach.Where))
                    .Take(step.ForEach.Max)
                    .ToList<Evidence?>();
            foreach (var item in items)
            {
                var args = Fill(step.Args, item, evidence);
                if (args is not null && FixParameterValidator.Validate(brick.Parameters, args).IsValid)
                {
                    steps.Add(new FixStep(step.BrickId, args));
                }
            }
        }

        if (steps.Count == 0 || steps.Count > FixPlanValidator.MaxSteps)
        {
            return null;
        }

        var plan = new FixPlan(planId, steps, "recipe.run", recipe.Id);
        return new CompiledRecipe(recipe, plan, level, admin);
    }

    [GeneratedRegex("\\A\\{\\{(item|evidence\\.[A-Za-z][A-Za-z0-9_.]{0,40})\\.([A-Za-z][A-Za-z0-9_]{0,40})\\}\\}\\z")]
    private static partial Regex Template();

    private static Dictionary<string, string>? Fill(
        IReadOnlyDictionary<string, string> args,
        Evidence? item,
        IReadOnlyList<Evidence> evidence)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, raw) in args)
        {
            string? value;
            var m = Template().Match(raw);
            if (!m.Success)
            {
                value = raw.Contains("{{", StringComparison.Ordinal) ? null : raw;
            }
            else if (m.Groups[1].Value == "item")
            {
                value = item?.Data.GetValueOrDefault(m.Groups[2].Value);
            }
            else
            {
                var kind = m.Groups[1].Value["evidence.".Length..];
                value = evidence.FirstOrDefault(e => string.Equals(e.Kind, kind, StringComparison.Ordinal))
                    ?.Data.GetValueOrDefault(m.Groups[2].Value);
            }

            // قيمة من الأدلة بيانات غير موثوقة: لا تُقبل إن بدت قالباً، ثم يفحصها FixParameterValidator.
            if (value is null || value.Contains("{{", StringComparison.Ordinal))
            {
                return null;
            }

            result[name] = value;
        }

        return result;
    }
}
