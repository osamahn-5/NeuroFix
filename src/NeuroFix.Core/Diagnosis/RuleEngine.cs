using System.Globalization;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Diagnosis;

/// <summary>
/// محرك الترجيح: الثقة = مجموع أوزان الشروط المتحققة ÷ مجموع كل الأوزان.
/// الشروط ذات نفس نوع الدليل تُقيَّم على دليل واحد (الأفضل مطابقة). بيانات الأدلة غير موثوقة: لا تُنفَّذ ولا تُفسَّر كأوامر.
/// </summary>
public static class RuleEngine
{
    public static IReadOnlyList<Cause> Evaluate(
        IReadOnlyList<Evidence> evidence,
        IReadOnlyList<DiagnosisRule> rules,
        IFixRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(registry);

        var causes = new List<Cause>();
        foreach (var rule in rules)
        {
            var cause = EvaluateRule(rule, evidence, registry);
            if (cause is not null)
            {
                causes.Add(cause);
            }
        }

        return causes
            .OrderByDescending(c => c.Impact)
            .ThenByDescending(c => c.Confidence)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();
    }

    private static Cause? EvaluateRule(DiagnosisRule rule, IReadOnlyList<Evidence> evidence, IFixRegistry registry)
    {
        if (rule is null || rule.Conditions is null || rule.Conditions.Count == 0)
        {
            return null;
        }

        var total = rule.Conditions.Sum(c => c.Weight);
        if (!(total > 0))
        {
            return null;
        }

        var matched = 0.0;
        var evidenceIds = new List<string>();
        foreach (var group in rule.Conditions.GroupBy(c => c.EvidenceKind, StringComparer.Ordinal))
        {
            var candidates = evidence.Where(e => e is not null && string.Equals(e.Kind, group.Key, StringComparison.Ordinal));
            var bestWeight = 0.0;
            Evidence? best = null;
            foreach (var e in candidates)
            {
                var w = group.Where(c => Matches(c, e)).Sum(c => c.Weight);
                if (w > bestWeight)
                {
                    bestWeight = w;
                    best = e;
                }
            }

            if (best is not null)
            {
                matched += bestWeight;
                evidenceIds.Add(best.Id);
            }
        }

        var confidence = Math.Clamp(matched / total, 0.0, 1.0);
        if (matched <= 0 || confidence < rule.MinScore)
        {
            return null;
        }

        var bricks = (rule.SuggestedBrickIds ?? [])
            .Where(id => id is not null && registry.TryGet(id, out _))
            .Distinct(StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();

        return new Cause(rule.Id, rule.TitleKey, confidence, rule.Impact, evidenceIds.AsReadOnly(), bricks);
    }

    private static bool Matches(Condition c, Evidence e)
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
