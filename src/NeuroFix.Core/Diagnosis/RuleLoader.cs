// صيغة ملف القواعد (JSON). أسماء الخصائص camelCase، والتعدادات نصوص (غير حساسة لحالة الأحرف):
//
// {
//   "rules": [
//     {
//       "id": "perf.disk_full",
//       "section": "performance",          // performance|gaming|network|hardware|apps|updates
//       "titleKey": "diag.perf.disk_full.title",
//       "impact": "high",                  // info|low|medium|high|critical
//       "minScore": 0.6,                   // 0..1
//       "conditions": [
//         { "evidenceKind": "disk.volume", "field": "usedPercent", "op": "gte", "value": "90", "weight": 0.7 },
//         { "evidenceKind": "disk.volume", "field": "isSystem",    "op": "eq",  "value": "true", "weight": 0.3 },
//         { "evidenceKind": "temp.size",   "field": "bytes",       "op": "exists", "weight": 0.2 }
//       ],
//       "suggestedBrickIds": [ "perf.clean_temp" ]
//     }
//   ]
// }
//
// الجذر قد يكون مصفوفة قواعد مباشرة [ {...}, {...} ] أو كائناً {"rules":[...]}؛ التعدادات غير حساسة لحالة الأحرف (High أو high).
// op: gt|gte|lt|lte|eq|exists. "value" نص (الأرقام تُقبل أيضاً وتُحوَّل لنص)؛ يُهمل مع exists.
// الشروط ذات نفس evidenceKind تُقيَّم على دليل واحد (الأفضل مطابقة)، فلا يختلط قرص بآخر.
// قاعدة معطوبة (حقل ناقص، تعداد مجهول، وزن خارج 0..1، لا شروط...) تُتجاهل وحدها؛ JSON معطوب كلياً = قائمة فارغة.

using System.Globalization;
using System.Text.Json;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Diagnosis;

/// <summary>يقرأ قواعد التشخيص من JSON بتسامح: لا يرمي استثناءً أبداً.</summary>
public static class RuleLoader
{
    public static IReadOnlyList<DiagnosisRule> Load(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            JsonElement rulesEl;
            if (root.ValueKind == JsonValueKind.Array)
            {
                rulesEl = root;
            }
            else if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("rules", out var inner)
                && inner.ValueKind == JsonValueKind.Array)
            {
                rulesEl = inner;
            }
            else
            {
                return [];
            }

            var result = new List<DiagnosisRule>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var el in rulesEl.EnumerateArray())
            {
                var rule = TryParseRule(el);
                if (rule is not null && seen.Add(rule.Id))
                {
                    result.Add(rule);
                }
            }

            return result.AsReadOnly();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DiagnosisRule? TryParseRule(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = GetString(el, "id");
        var titleKey = GetString(el, "titleKey");
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(titleKey))
        {
            return null;
        }

        if (!TryGetEnum<SectionId>(el, "section", out var section)
            || !TryGetEnum<Severity>(el, "impact", out var impact)
            || !TryGetNumber(el, "minScore", out var minScore)
            || minScore < 0 || minScore > 1)
        {
            return null;
        }

        if (!el.TryGetProperty("conditions", out var condsEl) || condsEl.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var conditions = new List<Condition>();
        foreach (var c in condsEl.EnumerateArray())
        {
            var cond = TryParseCondition(c);
            if (cond is null)
            {
                return null; // شرط معطوب = القاعدة كلها معطوبة
            }

            conditions.Add(cond);
        }

        if (conditions.Count == 0 || conditions.Sum(c => c.Weight) <= 0)
        {
            return null;
        }

        var bricks = new List<string>();
        if (el.TryGetProperty("suggestedBrickIds", out var bricksEl))
        {
            if (bricksEl.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var b in bricksEl.EnumerateArray())
            {
                if (b.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(b.GetString()))
                {
                    return null;
                }

                bricks.Add(b.GetString()!);
            }
        }

        return new DiagnosisRule(id, section, titleKey, impact, conditions.AsReadOnly(), minScore, bricks.AsReadOnly());
    }

    private static Condition? TryParseCondition(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var kind = GetString(el, "evidenceKind");
        var field = GetString(el, "field");
        if (string.IsNullOrWhiteSpace(kind) || string.IsNullOrWhiteSpace(field)
            || !TryGetEnum<Op>(el, "op", out var op)
            || !TryGetNumber(el, "weight", out var weight)
            || weight < 0 || weight > 1)
        {
            return null;
        }

        string? value = null;
        if (el.TryGetProperty("value", out var v))
        {
            value = v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetDouble().ToString("R", CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => null,
            };
            if (value is null && v.ValueKind is not JsonValueKind.Null)
            {
                return null;
            }
        }

        if (op != Op.Exists && value is null)
        {
            return null;
        }

        return new Condition(kind, field, op, value, weight);
    }

    private static string? GetString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool TryGetNumber(JsonElement el, string name, out double value)
    {
        value = 0;
        return el.TryGetProperty(name, out var p)
            && p.ValueKind == JsonValueKind.Number
            && p.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static bool TryGetEnum<T>(JsonElement el, string name, out T value)
        where T : struct, Enum
    {
        value = default;
        var s = GetString(el, name);
        return s is not null
            && !int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
            && Enum.TryParse(s, ignoreCase: true, out value)
            && Enum.IsDefined(value);
    }
}
