using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;

namespace NeuroFix.Core.Recipes;

/// <summary>
/// منطق مقارنة شرط واحد بحقل في دليل، مشترك بين <see cref="RuleEngine"/> والوصفات (نفس الدلالة حرفياً).
/// قيم الأدلة غير موثوقة: تُقارن فقط ولا تُفسَّر أبداً.
/// </summary>
internal static class ConditionMatcher
{
    public static bool Matches(string field, Op op, string? value, Evidence e)
    {
        if (e?.Data is null || field is null || !e.Data.TryGetValue(field, out var actual) || actual is null)
        {
            return false;
        }

        if (op == Op.Exists)
        {
            return true;
        }

        if (value is null)
        {
            return false;
        }

        if (op == Op.Eq)
        {
            if (TryNumber(actual, out var a) && TryNumber(value, out var b))
            {
                return a == b;
            }

            return string.Equals(actual.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        if (!TryNumber(actual, out var left) || !TryNumber(value, out var right))
        {
            return false;
        }

        return op switch
        {
            Op.Gt => left > right,
            Op.Gte => left >= right,
            Op.Lt => left < right,
            Op.Lte => left <= right,
            _ => false,
        };
    }

    /// <summary>كل الشروط تتحقق على الدليل نفسه (AND). قائمة فارغة = يكفي وجود الدليل.</summary>
    public static bool MatchesAll(IReadOnlyList<RecipeCondition>? where, Evidence e)
    {
        if (e is null)
        {
            return false;
        }

        if (where is null)
        {
            return true;
        }

        foreach (var c in where)
        {
            if (c is null || !Matches(c.Field, c.Op, c.Value, e))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
