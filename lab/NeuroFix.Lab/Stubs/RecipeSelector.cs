using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Lab.Stubs;

// ⚠ بديل مؤقت لـ NeuroFix.Core.Recipes.RecipeSelector وConditionMatcher (Task A) بالتوقيع نفسه. يُحذف عند دمج A.

/// <summary>بديل مؤقت لمختار الوصفات (المختبر يمرّر الوصفة بحالة Active فلا يحتاج منطق Canary).</summary>
public static class RecipeSelector
{
    public static IReadOnlyList<Recipe> Select(
        IReadOnlyList<Recipe> recipes,
        IReadOnlyList<Cause> causes,
        IReadOnlyList<Evidence> evidence,
        DeviceContext device,
        Suspensions suspended)
    {
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(causes);
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(suspended);

        var causeIds = causes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return recipes
            .Where(r => r.Status == RecipeStatus.Active)
            .Where(r => !suspended.RecipeIds.Contains(r.Id, StringComparer.Ordinal))
            .Where(r => r.ProblemIds.Any(causeIds.Contains))
            .Where(r => Applies(r.Applicability, device))
            .Where(r => r.Preconditions.All(p => evidence.Any(e => ConditionMatcher.MatchesAll(e, p.EvidenceKind, p.Where))))
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static bool Applies(RecipeApplicability a, DeviceContext d) =>
        d.WindowsBuild >= a.MinWindowsBuild
        && (a.MaxWindowsBuild is null || d.WindowsBuild <= a.MaxWindowsBuild)
        && !a.ExcludeBuilds.Contains(d.WindowsBuild)
        && a.Arch.Contains(d.Arch, StringComparer.Ordinal);
}

/// <summary>منطق المقارنة نفسه في <see cref="RuleEngine"/> (نسخة مؤقتة حتى يستخرجه Task A).</summary>
internal static class ConditionMatcher
{
    public static bool MatchesAll(Evidence e, string kind, IReadOnlyList<RecipeCondition> where) =>
        e is not null
        && string.Equals(e.Kind, kind, StringComparison.Ordinal)
        && where.All(c => Matches(c, e));

    private static bool Matches(RecipeCondition c, Evidence e)
    {
        if (e.Data is null || !e.Data.TryGetValue(c.Field, out var actual) || actual is null)
        {
            return false;
        }

        if (c.Op == Op.Exists)
        {
            return true;
        }

        if (c.Value is null)
        {
            return false;
        }

        if (c.Op == Op.Eq)
        {
            if (TryNumber(actual, out var a) && TryNumber(c.Value, out var b))
            {
                return a == b;
            }

            return string.Equals(actual.Trim(), c.Value.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        if (!TryNumber(actual, out var left) || !TryNumber(c.Value, out var right))
        {
            return false;
        }

        return c.Op switch
        {
            Op.Gt => left > right,
            Op.Gte => left >= right,
            Op.Lt => left < right,
            Op.Lte => left <= right,
            _ => false,
        };
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
