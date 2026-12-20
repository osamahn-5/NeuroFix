using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Recipes;

/// <summary>
/// يحوّل وصفة إلى <see cref="FixPlan"/>. القوالب تُملأ من الأدلة (غير الموثوقة) قيمةً كاملة لا دمجاً،
/// ثم تمر كل خطوة على <see cref="FixParameterValidator"/>: الخطوة المخالفة تُهمل وحدها، والخطة كلها على
/// <see cref="FixPlanValidator"/>. المستوى و«يحتاج مدير» من كل لبنات الوصفة (الأعلى).
/// </summary>
public static class RecipeCompiler
{
    /// <returns>null إن كانت لبنة غير مسجّلة، أو قالب معطوب، أو لم تبقَ خطوة صالحة.</returns>
    public static CompiledRecipe? Compile(Recipe recipe, IReadOnlyList<Evidence> evidence, IFixRegistry registry, string planId)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(registry);
        if (string.IsNullOrWhiteSpace(planId) || recipe.Steps is null || recipe.Steps.Count == 0)
        {
            return null;
        }

        // 1) كل اللبنات مسجّلة، والمستوى/المدير من أعلاها.
        var level = FixLevel.Safe;
        var requiresAdmin = false;
        var bricks = new List<IFixBrick>(recipe.Steps.Count);
        foreach (var step in recipe.Steps)
        {
            if (step?.BrickId is null || !registry.TryGet(step.BrickId, out var brick))
            {
                return null;
            }

            if (brick.Level > level)
            {
                level = brick.Level;
            }

            requiresAdmin |= brick.RequiresAdmin;
            bricks.Add(brick);
        }

        // 2) توسيع الخطوات وملء القوالب.
        var steps = new List<FixStep>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < recipe.Steps.Count; i++)
        {
            var step = recipe.Steps[i];
            var brick = bricks[i];
            if (!TemplatesWellFormed(step))
            {
                return null; // وصفة معطوبة (لم تأتِ من المحلّل): لا نحاول تخمين معناها.
            }

            if (step.ForEach is null)
            {
                TryAdd(brick, step, null, evidence, steps, keys);
                continue;
            }

            var added = 0;
            foreach (var item in evidence)
            {
                if (added >= step.ForEach.Max || steps.Count >= FixPlanValidator.MaxSteps)
                {
                    break;
                }

                if (item is null
                    || !string.Equals(item.Kind, step.ForEach.EvidenceKind, StringComparison.Ordinal)
                    || !ConditionMatcher.MatchesAll(step.ForEach.Where, item))
                {
                    continue;
                }

                if (TryAdd(brick, step, item, evidence, steps, keys))
                {
                    added++;
                }
            }
        }

        if (steps.Count == 0)
        {
            return null;
        }

        var plan = new FixPlan(planId, steps.AsReadOnly(), RecipeKeys.PlanReason, recipe.Id);
        var validation = FixPlanValidator.Validate(plan, registry);
        return validation.IsValid ? new CompiledRecipe(recipe, plan, level, requiresAdmin) : null;
    }

    private static bool TemplatesWellFormed(RecipeStep step)
    {
        if (step.Args is null)
        {
            return false;
        }

        foreach (var pair in step.Args)
        {
            if (pair.Key is null || pair.Value is null)
            {
                return false;
            }

            var kind = RecipeParser.ParseArgValue(pair.Value, out _, out _);
            if (kind == TemplateParse.Bad || (kind == TemplateParse.Item && step.ForEach is null))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>يملأ المعاملات ويفحصها؛ يضيف الخطوة فقط إن كانت صالحة وغير مكررة.</summary>
    private static bool TryAdd(
        IFixBrick brick,
        RecipeStep step,
        Evidence? item,
        IReadOnlyList<Evidence> evidence,
        List<FixStep> steps,
        HashSet<string> keys)
    {
        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in step.Args)
        {
            var resolved = Resolve(pair.Value, item, evidence);
            if (resolved is null)
            {
                return false;
            }

            args[pair.Key] = resolved;
        }

        if (!FixParameterValidator.Validate(brick.Parameters, args).IsValid)
        {
            return false;
        }

        // خطوة مطابقة تماماً لخطوة سابقة (دليلان بنفس الاسم مثلاً) لا تُكرَّر.
        var key = brick.Id + "\u0000" + string.Join("\u0000", args.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => a.Key + "=" + a.Value));
        if (!keys.Add(key))
        {
            return false;
        }

        steps.Add(new FixStep(brick.Id, args.AsReadOnly()));
        return true;
    }

    /// <summary>
    /// قيمة حرفية كما هي، أو قيمة حقل الدليل كاملة. قيمة من الأدلة تحوي <c>{{</c> أو <c>}}</c> تُرفض
    /// (لا تُفسَّر أبداً كقالب ثانٍ). null = لا قيمة صالحة فتُهمل الخطوة.
    /// </summary>
    private static string? Resolve(string template, Evidence? item, IReadOnlyList<Evidence> evidence)
    {
        string? value;
        switch (RecipeParser.ParseArgValue(template, out var kind, out var field))
        {
            case TemplateParse.Literal:
                return template;
            case TemplateParse.Item:
                value = Field(item, field!);
                break;
            case TemplateParse.Evidence:
                var first = evidence.FirstOrDefault(e => e is not null && string.Equals(e.Kind, kind, StringComparison.Ordinal));
                value = Field(first, field!);
                break;
            default:
                return null;
        }

        if (value is null
            || value.Contains("{{", StringComparison.Ordinal)
            || value.Contains("}}", StringComparison.Ordinal))
        {
            return null;
        }

        return value;
    }

    private static string? Field(Evidence? e, string field) =>
        e?.Data is not null && e.Data.TryGetValue(field, out var v) ? v : null;
}
