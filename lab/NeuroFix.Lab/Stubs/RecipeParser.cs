using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Lab.Stubs;

// ⚠ بديل مؤقت لـ NeuroFix.Core.Recipes.RecipeParser (Task A) بالتوقيع نفسه. يُحذف عند دمج A.
// محلّل رقيق: يقرأ الحقول التي يحتاجها المختبر فقط؛ التحقق الصارم الكامل (الحقول المجهولة، القوالب، الحدود) مسؤولية A.

/// <summary>سبب رفض الوصفة (نسخة مطابقة لتعداد Task A).</summary>
public enum RecipeRejectReason
{
    None,
    Malformed,
    UnknownField,
    BadTemplate,
    BadStatus,
    LimitsExceeded,
}

/// <summary>بديل مؤقت لمحلّل الوصفات.</summary>
public static class RecipeParser
{
    public static RecipeRejectReason TryParse(JsonElement el, bool inPack, out Recipe? recipe)
    {
        recipe = null;
        try
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                return RecipeRejectReason.Malformed;
            }

            var hasStatus = el.TryGetProperty("status", out var statusEl);
            if (!inPack && (hasStatus || el.TryGetProperty("canaryPercent", out _)))
            {
                return RecipeRejectReason.BadStatus;
            }

            var status = RecipeStatus.Proposed;
            int? canary = null;
            if (inPack)
            {
                if (!hasStatus || !Enum.TryParse(statusEl.GetString(), ignoreCase: false, out status)
                    || status is not (RecipeStatus.Approved or RecipeStatus.Active))
                {
                    return RecipeRejectReason.BadStatus;
                }

                if (el.TryGetProperty("canaryPercent", out var c) && c.ValueKind == JsonValueKind.Number)
                {
                    canary = c.GetInt32();
                }
            }

            var steps = new List<RecipeStep>();
            foreach (var s in el.GetProperty("steps").EnumerateArray())
            {
                var args = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var a in s.GetProperty("args").EnumerateObject())
                {
                    args[a.Name] = a.Value.GetString() ?? throw new FormatException();
                }

                RecipeForEach? forEach = null;
                if (s.TryGetProperty("forEach", out var f) && f.ValueKind == JsonValueKind.Object)
                {
                    forEach = new RecipeForEach(
                        f.GetProperty("evidenceKind").GetString()!,
                        Conditions(f.GetProperty("where")),
                        f.GetProperty("max").GetInt32());
                }

                steps.Add(new RecipeStep(s.GetProperty("brickId").GetString()!, args, forEach));
            }

            var verify = el.GetProperty("verify");
            var app = el.GetProperty("applicability");
            int? maxBuild = app.GetProperty("maxWindowsBuild").ValueKind == JsonValueKind.Number
                ? app.GetProperty("maxWindowsBuild").GetInt32()
                : null;

            recipe = new Recipe(
                el.GetProperty("id").GetString()!,
                el.GetProperty("version").GetInt32(),
                [.. el.GetProperty("problemIds").EnumerateArray().Select(p => p.GetString()!)],
                [.. el.GetProperty("preconditions").EnumerateArray().Select(p =>
                    new EvidenceMatch(p.GetProperty("evidenceKind").GetString()!, Conditions(p.GetProperty("where"))))],
                steps,
                new RecipeVerify(
                    verify.GetProperty("metric").GetString()!,
                    Enum.Parse<Direction>(verify.GetProperty("direction").GetString()!),
                    verify.GetProperty("threshold").GetDouble()),
                el.GetProperty("rollbackPolicy").GetString() switch
                {
                    "auto" => RollbackPolicy.Auto,
                    "ask" => RollbackPolicy.Ask,
                    "none" => RollbackPolicy.None,
                    _ => throw new FormatException(),
                },
                new RecipeApplicability(
                    app.GetProperty("minWindowsBuild").GetInt32(),
                    maxBuild,
                    [.. app.GetProperty("arch").EnumerateArray().Select(a => a.GetString()!)],
                    [.. app.GetProperty("excludeBuilds").EnumerateArray().Select(b => b.GetInt32())]),
                status,
                canary);
            return RecipeRejectReason.None;
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            recipe = null;
            return RecipeRejectReason.Malformed;
        }
    }

    private static List<RecipeCondition> Conditions(JsonElement where) =>
        [.. where.EnumerateArray().Select(w => new RecipeCondition(
            w.GetProperty("field").GetString()!,
            Enum.Parse<Op>(w.GetProperty("op").GetString()!),
            w.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : null))];
}
