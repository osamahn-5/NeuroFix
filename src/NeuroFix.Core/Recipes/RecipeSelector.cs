using NeuroFix.Core.Contracts;
using NeuroFix.Core.Knowledge;

namespace NeuroFix.Core.Recipes;

/// <summary>
/// يختار الوصفات المسموح تنفيذها على هذا الجهاز الآن. الترتيب: الحالة (Active، أو Approved داخل Canary فقط)،
/// ثم الإيقاف، ثم تقاطع <c>problemIds</c> مع الأسباب، ثم الانطباق على الجهاز، ثم الشروط المسبقة.
/// الناتج: Active قبل Approved، ثم بالمعرّف.
/// </summary>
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

        var causeIds = new HashSet<string>(
            causes.Where(c => c?.Id is not null).Select(c => c.Id),
            StringComparer.Ordinal);

        var selected = new List<Recipe>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var recipe in recipes)
        {
            if (recipe is null
                || !StatusAllows(recipe, device)
                || IsSuspended(recipe, suspended)
                || !(recipe.ProblemIds ?? []).Any(causeIds.Contains)
                || !Applies(recipe.Applicability, device)
                || !PreconditionsHold(recipe.Preconditions, evidence)
                || !seen.Add(recipe.Id))
            {
                continue;
            }

            selected.Add(recipe);
        }

        return selected
            .OrderBy(r => r.Status == RecipeStatus.Active ? 0 : 1)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();
    }

    /// <summary>Active دائماً؛ Approved فقط بموافقة المشاركة و<c>installId</c> وداخل نسبة Canary. غير ذلك لا يُنفَّذ أبداً.</summary>
    private static bool StatusAllows(Recipe recipe, DeviceContext device)
    {
        switch (recipe.Status)
        {
            case RecipeStatus.Active:
                return true;
            case RecipeStatus.Approved:
                return device.CanaryEligible
                    && !string.IsNullOrWhiteSpace(device.InstallId)
                    && recipe.CanaryPercent is int percent
                    && RecipeParser.AllowedCanaryPercents.Contains(percent)
                    && CanaryGate.IsIncluded(device.InstallId, recipe.Id, percent);
            default:
                return false;
        }
    }

    /// <summary>الوصفة موقوفة إن أُوقف معرّفها أو أي لبنة من لبناتها.</summary>
    private static bool IsSuspended(Recipe recipe, Suspensions suspended)
    {
        if ((suspended.RecipeIds ?? []).Contains(recipe.Id, StringComparer.Ordinal))
        {
            return true;
        }

        var bricks = suspended.BrickIds ?? [];
        return (recipe.Steps ?? []).Any(s => s is null || bricks.Contains(s.BrickId, StringComparer.Ordinal));
    }

    private static bool Applies(RecipeApplicability? a, DeviceContext device)
    {
        if (a is null)
        {
            return false;
        }

        return device.WindowsBuild >= a.MinWindowsBuild
            && (a.MaxWindowsBuild is not int max || device.WindowsBuild <= max)
            && !(a.ExcludeBuilds ?? []).Contains(device.WindowsBuild)
            && device.Arch is not null
            && (a.Arch ?? []).Contains(device.Arch, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>كل شرط مسبق: يوجد دليل واحد من النوع تتحقق فيه كل شروط where معاً.</summary>
    private static bool PreconditionsHold(IReadOnlyList<EvidenceMatch>? preconditions, IReadOnlyList<Evidence> evidence)
    {
        foreach (var p in preconditions ?? [])
        {
            if (p is null || !evidence.Any(e => e is not null
                && string.Equals(e.Kind, p.EvidenceKind, StringComparison.Ordinal)
                && ConditionMatcher.MatchesAll(p.Where, e)))
            {
                return false;
            }
        }

        return true;
    }
}
